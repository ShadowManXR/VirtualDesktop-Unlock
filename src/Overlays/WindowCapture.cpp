// Desktop capture only. Kept separate from the DLL loaded into OpenXR games.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <roapi.h>
#include <d3d11.h>
#include <dxgi.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <algorithm>
#include <atomic>
#include <cmath>
#include <memory>
#include <mutex>
#include <unordered_map>

using namespace winrt;
using namespace winrt::Windows::Graphics;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;

namespace {
struct Apartment {
    HRESULT result = RoInitialize(RO_INIT_MULTITHREADED);
    ~Apartment() { if (SUCCEEDED(result)) RoUninitialize(); }
};

struct NativeWindowCapture : std::enable_shared_from_this<NativeWindowCapture> {
    com_ptr<ID3D11Device> device;
    com_ptr<ID3D11DeviceContext> context;
    IDirect3DDevice winrtDevice{nullptr};
    GraphicsCaptureItem item{nullptr};
    Direct3D11CaptureFramePool pool{nullptr};
    GraphicsCaptureSession session{nullptr};
    event_token arrived{}, closedToken{};
    bool arrivedAttached = false, closedAttached = false;
    com_ptr<ID3D11Texture2D> latest, staging;
    SizeInt32 poolSize{};
    std::mutex mutex;
    std::atomic<bool> closed{false};
    std::atomic<bool> stopped{false};
    std::atomic<HRESULT> error{S_OK};
    bool ready = false;

    void Start(HWND window, DWORD expectedProcess) {
        DWORD process{}; GetWindowThreadProcessId(window, &process);
        if (!IsWindow(window) || process != expectedProcess) throw_hresult(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
        if (!GraphicsCaptureSession::IsSupported()) throw_hresult(E_NOTIMPL);
        check_hresult(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            nullptr, 0, D3D11_SDK_VERSION, device.put(), nullptr, context.put()));
        auto dxgi = device.as<IDXGIDevice>();
        com_ptr<::IInspectable> inspectable;
        check_hresult(CreateDirect3D11DeviceFromDXGIDevice(dxgi.get(), inspectable.put()));
        winrtDevice = inspectable.as<IDirect3DDevice>();
        auto interop = get_activation_factory<GraphicsCaptureItem, IGraphicsCaptureItemInterop>();
        check_hresult(interop->CreateForWindow(window, guid_of<GraphicsCaptureItem>(), put_abi(item)));
        poolSize = item.Size();
        if (poolSize.Width <= 0 || poolSize.Height <= 0) throw_hresult(E_INVALIDARG);
        pool = Direct3D11CaptureFramePool::CreateFreeThreaded(winrtDevice, DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, poolSize);
        auto weak = weak_from_this();
        arrived = pool.FrameArrived([weak](auto const& sender, auto const&) { if (auto self = weak.lock()) self->Frame(sender); });
        arrivedAttached = true;
        closedToken = item.Closed([weak](auto const&, auto const&) { if (auto self = weak.lock()) self->closed = true; });
        closedAttached = true;
        session = pool.CreateCaptureSession(item);
        try { session.IsCursorCaptureEnabled(false); } catch (hresult_error const&) { /* Optional on Windows 10 1903. */ }
        session.StartCapture();
    }

    void Frame(Direct3D11CaptureFramePool const& sender) noexcept {
        Direct3D11CaptureFrame frame{nullptr};
        bool resize = false; SizeInt32 size{};
        try {
            if (closed) return;
            frame = sender.TryGetNextFrame();
            if (!frame) return;
            size = frame.ContentSize();
            if (size.Width <= 0 || size.Height <= 0 || size.Width > 16384 || size.Height > 16384) throw_hresult(E_INVALIDARG);
            auto access = frame.Surface().as<::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess>();
            com_ptr<ID3D11Texture2D> texture;
            check_hresult(access->GetInterface(guid_of<ID3D11Texture2D>(), texture.put_void()));
            D3D11_TEXTURE2D_DESC source{}; texture->GetDesc(&source);
            auto width = std::min(source.Width, static_cast<UINT>(size.Width));
            auto height = std::min(source.Height, static_cast<UINT>(size.Height));
            {
                std::lock_guard<std::mutex> guard(mutex);
                D3D11_TEXTURE2D_DESC previous{}; if (latest) latest->GetDesc(&previous);
                if (!latest || previous.Width != width || previous.Height != height) {
                    latest = nullptr; staging = nullptr;
                    D3D11_TEXTURE2D_DESC desc{}; desc.Width = width; desc.Height = height; desc.MipLevels = desc.ArraySize = 1;
                    desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM; desc.SampleDesc.Count = 1;
                    check_hresult(device->CreateTexture2D(&desc, nullptr, latest.put()));
                }
                D3D11_BOX box{0, 0, 0, width, height, 1};
                context->CopySubresourceRegion(latest.get(), 0, 0, 0, 0, texture.get(), 0, &box);
                ready = true; error = S_OK;
            }
            resize = size.Width != poolSize.Width || size.Height != poolSize.Height;
        } catch (hresult_error const& e) { error = e.code(); }
          catch (...) { error = E_FAIL; }
        try {
            if (frame) frame.Close();
            if (resize && !closed) {
                sender.Recreate(winrtDevice, DirectXPixelFormat::B8G8R8A8UIntNormalized, 2, size);
                poolSize = size;
            }
        } catch (hresult_error const& e) { error = e.code(); }
          catch (...) { error = E_FAIL; }
    }

    HRESULT Read(uint8_t* output, uint32_t capacity, int width, int height) {
        if (!output || width <= 0 || height <= 0 || width > 2048 || height > 2048 || capacity < static_cast<uint64_t>(width) * height * 4) return E_INVALIDARG;
        if (closed) return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);
        if (FAILED(error)) return error;
        std::lock_guard<std::mutex> guard(mutex);
        if (!ready || !latest) return S_FALSE;
        D3D11_TEXTURE2D_DESC desc{}; latest->GetDesc(&desc);
        if (!staging) {
            auto readback = desc; readback.Usage = D3D11_USAGE_STAGING; readback.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
            check_hresult(device->CreateTexture2D(&readback, nullptr, staging.put()));
        }
        context->CopyResource(staging.get(), latest.get());
        D3D11_MAPPED_SUBRESOURCE mapped{};
        check_hresult(context->Map(staging.get(), 0, D3D11_MAP_READ, 0, &mapped));
        // Fit the complete window without stretching or exposing old-source pixels.
        double scale = std::min(static_cast<double>(width) / desc.Width, static_cast<double>(height) / desc.Height);
        int scaledWidth = std::max(1, static_cast<int>(desc.Width * scale)), scaledHeight = std::max(1, static_cast<int>(desc.Height * scale));
        int left = (width - scaledWidth) / 2, top = (height - scaledHeight) / 2;
        memset(output, 0, static_cast<size_t>(width) * height * 4);
        for (int y = 0; y < height; ++y) for (int x = 0; x < width; ++x) output[(static_cast<size_t>(y) * width + x) * 4 + 3] = 255;
        auto pixels = static_cast<const uint8_t*>(mapped.pData);
        for (int y = 0; y < scaledHeight; ++y) {
            float sy = std::clamp((y + .5f) * desc.Height / scaledHeight - .5f, 0.f, static_cast<float>(desc.Height - 1));
            auto y0 = static_cast<UINT>(sy), y1 = std::min(y0 + 1, desc.Height - 1); float fy = sy - y0;
            for (int x = 0; x < scaledWidth; ++x) {
                float sx = std::clamp((x + .5f) * desc.Width / scaledWidth - .5f, 0.f, static_cast<float>(desc.Width - 1));
                auto x0 = static_cast<UINT>(sx), x1 = std::min(x0 + 1, desc.Width - 1); float fx = sx - x0;
                auto target = output + (static_cast<size_t>(top + y) * width + left + x) * 4;
                for (int c = 0; c < 3; ++c) {
                    float a = pixels[static_cast<size_t>(y0) * mapped.RowPitch + x0 * 4 + c] * (1 - fx) + pixels[static_cast<size_t>(y0) * mapped.RowPitch + x1 * 4 + c] * fx;
                    float b = pixels[static_cast<size_t>(y1) * mapped.RowPitch + x0 * 4 + c] * (1 - fx) + pixels[static_cast<size_t>(y1) * mapped.RowPitch + x1 * 4 + c] * fx;
                    target[c] = static_cast<uint8_t>(a * (1 - fy) + b * fy + .5f);
                }
            }
        }
        context->Unmap(staging.get(), 0);
        return S_OK;
    }

    void Close() noexcept {
        if (stopped.exchange(true)) return;
        closed = true;
        try { if (pool && arrivedAttached) pool.FrameArrived(arrived); } catch (...) {}
        try { if (item && closedAttached) item.Closed(closedToken); } catch (...) {}
        try { if (session) session.Close(); } catch (...) {}
        try { if (pool) pool.Close(); } catch (...) {}
    }
    ~NativeWindowCapture() { Close(); }
};
std::mutex registry;
std::unordered_map<uint64_t, std::shared_ptr<NativeWindowCapture>> captures;
std::atomic<uint64_t> nextId{1};
}

extern "C" __declspec(dllexport) HRESULT __cdecl VDUnlockCaptureStart(HWND window, DWORD process, uint64_t* handle) noexcept {
    try {
        if (!handle) return E_POINTER;
        *handle = 0;
        Apartment apartment;
        if (FAILED(apartment.result)) return apartment.result;
        auto capture = std::make_shared<NativeWindowCapture>(); capture->Start(window, process);
        auto id = nextId.fetch_add(1);
        { std::lock_guard<std::mutex> guard(registry); captures[id] = capture; }
        *handle = id; return S_OK;
    } catch (hresult_error const& e) { return e.code(); } catch (...) { return E_FAIL; }
}
extern "C" __declspec(dllexport) HRESULT __cdecl VDUnlockCaptureRead(uint64_t handle, uint8_t* pixels, uint32_t capacity, int width, int height) noexcept {
    try {
        std::shared_ptr<NativeWindowCapture> capture;
        { std::lock_guard<std::mutex> guard(registry); auto found = captures.find(handle); if (found != captures.end()) capture = found->second; }
        return capture ? capture->Read(pixels, capacity, width, height) : E_HANDLE;
    } catch (hresult_error const& e) { return e.code(); } catch (...) { return E_FAIL; }
}
extern "C" __declspec(dllexport) void __cdecl VDUnlockCaptureStop(uint64_t handle) noexcept {
    Apartment apartment;
    std::shared_ptr<NativeWindowCapture> capture;
    { std::lock_guard<std::mutex> guard(registry); auto found = captures.find(handle); if (found != captures.end()) { capture = found->second; captures.erase(found); } }
    if (capture) capture->Close();
}
