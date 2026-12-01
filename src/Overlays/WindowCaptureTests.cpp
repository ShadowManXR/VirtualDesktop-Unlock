#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <d3d11.h>
#include <wrl/client.h>
#include <cstdint>
#include <cstdio>
#include <stdexcept>
#include <vector>
extern "C" __declspec(dllimport) HRESULT __cdecl VDUnlockCaptureStart(HWND, DWORD, uint64_t*);
extern "C" __declspec(dllimport) HRESULT __cdecl VDUnlockCaptureRead(uint64_t, uint8_t*, uint32_t, int, int);
extern "C" __declspec(dllimport) void __cdecl VDUnlockCaptureStop(uint64_t);
using Microsoft::WRL::ComPtr;
int checks = 0;
void Check(bool value, const char* text) { if (!value) throw std::runtime_error(text); ++checks; printf("PASS %s\n", text); }
void Pump() { MSG message{}; while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) {TranslateMessage(&message); DispatchMessageW(&message);} }
LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM w, LPARAM l) {
    if (message == WM_PAINT) {PAINTSTRUCT paint{}; auto dc = BeginPaint(window, &paint); RECT rect{}; GetClientRect(window, &rect); auto brush = CreateSolidBrush(RGB(220, 30, 30)); FillRect(dc, &rect, brush); DeleteObject(brush); EndPaint(window, &paint); return 0;}
    return DefWindowProcW(window, message, w, l);
}
bool ReadColor(uint64_t handle, int channel, int minimum, HRESULT& status) {
    std::vector<uint8_t> pixels(640 * 360 * 4);
    uint64_t deadline = GetTickCount64() + 5000;
    do {
        Pump(); status = VDUnlockCaptureRead(handle, pixels.data(), static_cast<uint32_t>(pixels.size()), 640, 360);
        if (SUCCEEDED(status) && status != S_FALSE && pixels[(180 * 640 + 320) * 4 + channel] > minimum) return true;
        if (FAILED(status)) return false;
        Sleep(20);
    } while (GetTickCount64() < deadline);
    return false;
}
int main() {
    setvbuf(stdout, nullptr, _IONBF, 0);
    HWND first{}, second{}; uint64_t capture = 0;
    try {
        WNDCLASSW klass{}; klass.lpfnWndProc = WindowProc; klass.hInstance = GetModuleHandleW(nullptr); klass.lpszClassName = L"VDUnlockCaptureTest"; RegisterClassW(&klass);
        first = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, klass.lpszClassName, L"VD Unlock capture test", WS_OVERLAPPEDWINDOW, 40, 40, 360, 280, nullptr, nullptr, klass.hInstance, nullptr);
        second = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, klass.lpszClassName, L"VD Unlock accelerated capture test", WS_OVERLAPPEDWINDOW, 40, 40, 360, 280, nullptr, nullptr, klass.hInstance, nullptr);
        Check(first && second, "Owned capture fixtures created");
        ShowWindow(first, SW_SHOWNOACTIVATE); UpdateWindow(first);
        ShowWindow(second, SW_SHOWNOACTIVATE); UpdateWindow(second); Pump();
        DXGI_SWAP_CHAIN_DESC desc{}; desc.BufferDesc.Width = 344; desc.BufferDesc.Height = 241; desc.BufferDesc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.SampleDesc.Count = 1; desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT; desc.BufferCount = 2; desc.OutputWindow = second; desc.Windowed = TRUE; desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
        ComPtr<ID3D11Device> device; ComPtr<ID3D11DeviceContext> context; ComPtr<IDXGISwapChain> swapchain;
        Check(SUCCEEDED(D3D11CreateDeviceAndSwapChain(nullptr, D3D_DRIVER_TYPE_HARDWARE, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION, &desc, &swapchain, &device, nullptr, &context)), "Accelerated window renderer created");
        ComPtr<ID3D11Texture2D> back; ComPtr<ID3D11RenderTargetView> target;
        swapchain->GetBuffer(0, IID_PPV_ARGS(&back)); device->CreateRenderTargetView(back.Get(), nullptr, &target);
        float green[] = {.03f, .85f, .03f, 1}; context->ClearRenderTargetView(target.Get(), green); swapchain->Present(0, 0); Pump();
        HRESULT status = VDUnlockCaptureStart(first, GetCurrentProcessId(), &capture);
        printf("GDI fixture start HRESULT: 0x%08lX\n", status);
        Check(SUCCEEDED(status), "Windows Graphics Capture starts for an occluded window");
        Check(ReadColor(capture, 2, 160, status), "Occluded window captures its own red content, not the covering window");
        VDUnlockCaptureStop(capture); capture = 0;
        status = VDUnlockCaptureStart(second, GetCurrentProcessId(), &capture);
        Check(SUCCEEDED(status), "Capture switches to a different accelerated window");
        bool greenCaptured = ReadColor(capture, 1, 160, status); printf("Accelerated frame HRESULT: 0x%08lX\n", status);
        Check(greenCaptured, "Accelerated window produces green pixels rather than black");
        target.Reset(); back.Reset();
        SetWindowPos(second, nullptr, 40, 40, 520, 340, SWP_NOACTIVATE | SWP_NOZORDER);
        Check(SUCCEEDED(swapchain->ResizeBuffers(0, 0, 0, DXGI_FORMAT_UNKNOWN, 0)), "Accelerated source can resize during capture");
        swapchain->GetBuffer(0, IID_PPV_ARGS(&back)); device->CreateRenderTargetView(back.Get(), nullptr, &target);
        float blue[] = {.03f, .03f, .85f, 1}; context->ClearRenderTargetView(target.Get(), blue); swapchain->Present(0, 0);
        Check(ReadColor(capture, 0, 160, status), "Resized source publishes updated blue pixels");
        VDUnlockCaptureStop(capture); capture = 0;
        status = VDUnlockCaptureStart(first, GetCurrentProcessId(), &capture);
        Check(SUCCEEDED(status) && ReadColor(capture, 2, 160, status), "Switching back starts fresh capture without stale pixels");
        VDUnlockCaptureStop(capture); capture = 0;
        uint64_t invalid = 0; Check(FAILED(VDUnlockCaptureStart(first, GetCurrentProcessId() + 1, &invalid)) && invalid == 0, "Stale window process identity is rejected");
        DestroyWindow(second); DestroyWindow(first);
        printf("Window capture checks passed: %d\n", checks); return 0;
    } catch (std::exception const& e) {
        if (capture) VDUnlockCaptureStop(capture);
        if (second) DestroyWindow(second); if (first) DestroyWindow(first);
        fprintf(stderr, "FAIL %s\n", e.what()); return 1;
    }
}
