// Experimental OpenXR overlay API layer. No game memory patches or network access.
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#define XR_USE_PLATFORM_WIN32
#define XR_USE_GRAPHICS_API_D3D11
#define XR_USE_GRAPHICS_API_D3D12
#define XR_NO_PROTOTYPES
#include <windows.h>
#include <d3d11.h>
#include <d3d12.h>
#include <d3d11on12.h>
#include <wrl/client.h>
#include <openxr/openxr.h>
#include <openxr/openxr_platform.h>
#include <openxr/openxr_loader_negotiation.h>
#include <algorithm>
#include <array>
#include <cmath>
#include <cstring>
#include <memory>
#include <mutex>
#include <unordered_map>
#include <vector>
#include <fstream>
#include <cstdio>
#include <shlobj.h>

using Microsoft::WRL::ComPtr;
namespace {
constexpr char LayerName[] = "XR_APILAYER_VDUnlock_overlays";
constexpr int Width = 1280, Height = 720, HeaderSize = 256;
constexpr size_t PixelBytes = Width * Height * 4;
#ifdef VD_OVERLAY_TEST
constexpr wchar_t MappingName[] = L"Local\\VDUnlock.Overlay.Test.Frame.v1";
constexpr wchar_t MutexName[] = L"Local\\VDUnlock.Overlay.Test.Lock.v1";
#else
constexpr wchar_t MappingName[] = L"Local\\VDUnlock.Overlay.Frame.v1";
constexpr wchar_t MutexName[] = L"Local\\VDUnlock.Overlay.Lock.v1";
#endif
struct FrameHeader {
    uint32_t magic, enabled, anchor, width, height, sequence;
    uint64_t heartbeat;
    float x, y, z, pitch, yaw, roll, panelWidth;
    uint32_t requestedEnabled;
};
static_assert(sizeof(FrameHeader) == 64);

void Log(const char* message) noexcept {
#ifdef VD_OVERLAY_TEST
    (void)message; return; // Unit tests must not pollute live game diagnostics.
#endif
    try {
        wchar_t local[MAX_PATH];
        if (FAILED(SHGetFolderPathW(nullptr, CSIDL_LOCAL_APPDATA, nullptr, 0, local))) return;
        std::wstring folder = std::wstring(local) + L"\\Virtual Desktop Unlock";
        CreateDirectoryW(folder.c_str(), nullptr); folder += L"\\Logs"; CreateDirectoryW(folder.c_str(), nullptr);
        auto file = folder + L"\\overlay-layer.log";
        WIN32_FILE_ATTRIBUTE_DATA attr{};
        if (GetFileAttributesExW(file.c_str(), GetFileExInfoStandard, &attr) && attr.nFileSizeLow > 1024 * 1024) {
            MoveFileExW(file.c_str(), (file + L".1").c_str(), MOVEFILE_REPLACE_EXISTING);
        }
        std::ofstream out(file, std::ios::app);
        SYSTEMTIME t{}; GetLocalTime(&t);
        out << t.wYear << '-' << t.wMonth << '-' << t.wDay << ' ' << t.wHour << ':' << t.wMinute << ':' << t.wSecond
            << " [" << GetCurrentProcessId() << "] " << message << '\n';
    } catch (...) {}
}

void LogResult(const char* stage, XrResult result) noexcept {
    char message[256]; sprintf_s(message, "%s: %d", stage, result); Log(message);
}

bool RequestedByHost() noexcept {
    HANDLE mapping = OpenFileMappingW(FILE_MAP_READ, FALSE, MappingName);
    if (!mapping) return false;
    auto shared = static_cast<const uint8_t*>(MapViewOfFile(mapping, FILE_MAP_READ, 0, 0, HeaderSize));
    bool enabled = false;
    if (shared) {
        FrameHeader header{}; memcpy(&header, shared, sizeof(header));
        enabled = header.magic == 0x56444F31 && (header.requestedEnabled == 1 || header.enabled == 1) && GetTickCount64() - header.heartbeat < 2000;
        UnmapViewOfFile(shared);
    }
    CloseHandle(mapping); return enabled;
}

struct Instance {
    XrInstance handle{};
    PFN_xrGetInstanceProcAddr get{};
#define FUNCTIONS(F) \
    F(DestroyInstance) F(CreateSession) F(DestroySession) F(EndFrame) F(GetSystemProperties) \
    F(CreateReferenceSpace) F(DestroySpace) F(CreateSwapchain) F(DestroySwapchain) \
    F(EnumerateSwapchainFormats) F(EnumerateSwapchainImages) F(AcquireSwapchainImage) \
    F(WaitSwapchainImage) F(ReleaseSwapchainImage) F(StringToPath) F(CreateActionSet) \
    F(DestroyActionSet) F(CreateAction) F(CreateActionSpace) F(SuggestInteractionProfileBindings) \
    F(AttachSessionActionSets) F(SyncActions) F(GetActionStatePose) F(LocateSpace)
#define DECLARE(name) PFN_xr##name name{};
    FUNCTIONS(DECLARE)
#undef DECLARE
    XrActionSet actions{};
    XrAction pose{};
    std::array<XrPath, 2> hands{};
    std::array<XrPath, 2> gripBindings{};
    std::vector<XrPath> profiles;
    bool ready = false;
    bool active = false;
    XrPath Path(const char* text) { XrPath p{}; StringToPath(handle, text, &p); return p; }
    void SetupActions() {
        hands = {Path("/user/hand/left"), Path("/user/hand/right")};
        gripBindings = {Path("/user/hand/left/input/grip/pose"), Path("/user/hand/right/input/grip/pose")};
        XrActionSetCreateInfo set{XR_TYPE_ACTION_SET_CREATE_INFO};
        strcpy_s(set.actionSetName, "vdunlock_overlay"); strcpy_s(set.localizedActionSetName, "VD Unlock Overlay");
        XrResult result = CreateActionSet(handle, &set, &actions);
        if (XR_FAILED(result)) { LogResult("Create overlay action set failed", result); return; }
        XrActionCreateInfo action{XR_TYPE_ACTION_CREATE_INFO};
        strcpy_s(action.actionName, "vdunlock_overlay_pose"); strcpy_s(action.localizedActionName, "VD Unlock Overlay Pose");
        action.actionType = XR_ACTION_TYPE_POSE_INPUT; action.countSubactionPaths = 2; action.subactionPaths = hands.data();
        result = CreateAction(actions, &action, &pose);
        if (XR_FAILED(result)) { LogResult("Create overlay pose action failed", result); return; }
        for (const char* profile : {"/interaction_profiles/khr/simple_controller", "/interaction_profiles/oculus/touch_controller",
                "/interaction_profiles/valve/index_controller", "/interaction_profiles/microsoft/motion_controller",
                "/interaction_profiles/htc/vive_controller"}) {
            XrPath path = Path(profile);
            XrActionSuggestedBinding bindings[] = {{pose, gripBindings[0]}, {pose, gripBindings[1]}};
            XrInteractionProfileSuggestedBinding info{XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING};
            info.interactionProfile = path; info.countSuggestedBindings = 2; info.suggestedBindings = bindings;
            if (XR_SUCCEEDED(SuggestInteractionProfileBindings(handle, &info))) profiles.push_back(path);
        }
        ready = true;
    }
};

struct Session {
    std::shared_ptr<Instance> instance;
    XrSession handle{};
    XrSpace view{}, local{}, stage{};
    std::array<XrSpace, 2> hands{};
    bool attached = false, synced = false, disabled = false;
    uint32_t maxLayers = 0;
    ComPtr<ID3D11Device> device;
    ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D11On12Device> bridge;
    ComPtr<ID3D12CommandQueue> queue;
    XrSwapchain swapchain{};
    std::vector<ComPtr<ID3D11Texture2D>> textures;
    uint32_t pendingIndex = 0;
    bool acquired = false;
    HANDLE mapping = nullptr, gate = nullptr;
    uint8_t* shared = nullptr;
    uint64_t nextConnect = 0;
    FrameHeader frame{};
    std::vector<uint8_t> pixels;
    uint32_t lastSequence = 0;
    bool uploaded = false;
    bool validFrame = false;
    bool lookToShow = false;
    float lookAngleDegrees = 15;
    int lastStatus = 0;
    std::mutex mutex;

    void Status(int value) {
        if (shared) {
            InterlockedExchange(reinterpret_cast<volatile LONG*>(shared + 64), value);
            InterlockedExchange64(reinterpret_cast<volatile LONG64*>(shared + 72), GetTickCount64());
        }
        if (lastStatus != value) {
            lastStatus = value;
            if (value == 2) Log("Unsupported graphics binding (D3D11 and D3D12 only).");
            if (value == 3) Log("Overlay rendering active.");
            if (value == 6) Log("Overlay failed; game frames are forwarded unchanged.");
        }
    }
    bool ReadFrame() {
        if (!shared) {
            if (GetTickCount64() < nextConnect) return false;
            nextConnect = GetTickCount64() + 1000;
            mapping = OpenFileMappingW(FILE_MAP_READ | FILE_MAP_WRITE, FALSE, MappingName);
            gate = OpenMutexW(SYNCHRONIZE | MUTEX_MODIFY_STATE, FALSE, MutexName);
            if (mapping && gate) shared = static_cast<uint8_t*>(MapViewOfFile(mapping, FILE_MAP_READ | FILE_MAP_WRITE, 0, 0, HeaderSize + PixelBytes));
            if (!shared) { if (mapping) CloseHandle(mapping); if (gate) CloseHandle(gate); mapping = gate = nullptr; return false; }
        }
        DWORD wait = WaitForSingleObject(gate, 0);
        if (wait != WAIT_OBJECT_0 && wait != WAIT_ABANDONED)
            return validFrame && !pixels.empty() && GetTickCount64() - frame.heartbeat < 2000;
        memcpy(&frame, shared, sizeof(frame));
        uint32_t visibility = 0; memcpy(&visibility, shared + 80, sizeof(visibility));
        lookToShow = visibility == 1;
        float angle = 0; memcpy(&angle, shared + 84, sizeof(angle));
        lookAngleDegrees = std::isfinite(angle) && angle >= 1 && angle <= 90 ? angle : 15;
        bool valid = frame.magic == 0x56444F31 && frame.enabled == 1 && frame.width == Width && frame.height == Height &&
            frame.anchor < 4 && GetTickCount64() - frame.heartbeat < 2000 &&
            std::isfinite(frame.panelWidth) && frame.panelWidth >= .1f && frame.panelWidth <= 3;
        const float* offsets = &frame.x;
        for (int i = 0; i < 6; ++i) if (!std::isfinite(offsets[i]) || std::abs(offsets[i]) > (i < 3 ? 5.f : 180.f)) valid = false;
        validFrame = valid;
        if (valid && (!uploaded || frame.sequence != lastSequence)) {
            // Allocate before taking the mutex on subsequent frames; at most 3.6 MiB.
            if (pixels.size() != PixelBytes) pixels.resize(PixelBytes);
            memcpy(pixels.data(), shared + HeaderSize, PixelBytes);
        }
        ReleaseMutex(gate);
        return valid;
    }
    void Initialize(const XrSessionCreateInfo* info) {
        XrSystemProperties properties{XR_TYPE_SYSTEM_PROPERTIES};
        if (XR_SUCCEEDED(instance->GetSystemProperties(instance->handle, info->systemId, &properties))) maxLayers = properties.graphicsProperties.maxLayerCount;
        for (auto p = static_cast<const XrBaseInStructure*>(info->next); p; p = p->next) {
            if (p->type == XR_TYPE_GRAPHICS_BINDING_D3D11_KHR) {
                device = reinterpret_cast<const XrGraphicsBindingD3D11KHR*>(p)->device;
                if (device) device->GetImmediateContext(&context);
            } else if (p->type == XR_TYPE_GRAPHICS_BINDING_D3D12_KHR) {
                auto binding = reinterpret_cast<const XrGraphicsBindingD3D12KHR*>(p);
                queue = binding->queue;
                IUnknown* queues[] = {binding->queue};
                if (SUCCEEDED(D3D11On12CreateDevice(binding->device, D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0,
                    queues, 1, 0, &device, &context, nullptr))) device.As(&bridge);
            }
        }
        XrReferenceSpaceCreateInfo space{XR_TYPE_REFERENCE_SPACE_CREATE_INFO}; space.poseInReferenceSpace.orientation.w = 1;
        space.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_VIEW; instance->CreateReferenceSpace(handle, &space, &view);
        space.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_LOCAL; instance->CreateReferenceSpace(handle, &space, &local);
        space.referenceSpaceType = XR_REFERENCE_SPACE_TYPE_STAGE;
        XrResult stageResult = instance->CreateReferenceSpace(handle, &space, &stage);
        if (XR_FAILED(stageResult)) { stage = XR_NULL_HANDLE; LogResult("Play-area reference space unavailable", stageResult); }
        if (instance->ready) for (int i = 0; i < 2; ++i) {
            XrActionSpaceCreateInfo action{XR_TYPE_ACTION_SPACE_CREATE_INFO};
            action.action = instance->pose; action.subactionPath = instance->hands[i]; action.poseInActionSpace.orientation.w = 1;
            instance->CreateActionSpace(handle, &action, &hands[i]);
        }
        Log("OpenXR session created.");
    }
    bool CreateImages() {
        if (swapchain) return true;
        uint32_t count = 0; auto& d = *instance;
        if (XR_FAILED(d.EnumerateSwapchainFormats(handle, 0, &count, nullptr))) return false;
        std::vector<int64_t> formats(count);
        if (XR_FAILED(d.EnumerateSwapchainFormats(handle, count, &count, formats.data()))) return false;
        // Captured desktop pixels are sRGB; the compositor interprets the sRGB format.
        if (std::find(formats.begin(), formats.end(), DXGI_FORMAT_B8G8R8A8_UNORM_SRGB) == formats.end()) return false;
        XrSwapchainCreateInfo create{XR_TYPE_SWAPCHAIN_CREATE_INFO};
        create.usageFlags = XR_SWAPCHAIN_USAGE_COLOR_ATTACHMENT_BIT | XR_SWAPCHAIN_USAGE_TRANSFER_DST_BIT;
        create.format = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB; create.sampleCount = 1;
        create.width = Width; create.height = Height; create.faceCount = 1; create.arraySize = 1; create.mipCount = 1;
        if (XR_FAILED(d.CreateSwapchain(handle, &create, &swapchain))) return false;
        if (XR_FAILED(d.EnumerateSwapchainImages(swapchain, 0, &count, nullptr)) || !count) return false;
        textures.resize(count);
        if (bridge) {
            std::vector<XrSwapchainImageD3D12KHR> images(count, {XR_TYPE_SWAPCHAIN_IMAGE_D3D12_KHR});
            if (XR_FAILED(d.EnumerateSwapchainImages(swapchain, count, &count, reinterpret_cast<XrSwapchainImageBaseHeader*>(images.data())))) return false;
            D3D11_RESOURCE_FLAGS flags{}; flags.BindFlags = D3D11_BIND_RENDER_TARGET;
            for (uint32_t i = 0; i < count; ++i) if (FAILED(bridge->CreateWrappedResource(images[i].texture, &flags,
                D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_RENDER_TARGET, IID_PPV_ARGS(&textures[i])))) return false;
        } else {
            std::vector<XrSwapchainImageD3D11KHR> images(count, {XR_TYPE_SWAPCHAIN_IMAGE_D3D11_KHR});
            if (XR_FAILED(d.EnumerateSwapchainImages(swapchain, count, &count, reinterpret_cast<XrSwapchainImageBaseHeader*>(images.data())))) return false;
            for (uint32_t i = 0; i < count; ++i) textures[i] = images[i].texture;
        }
        return true;
    }
    bool Upload() {
        if (uploaded && lastSequence == frame.sequence) return true;
        auto& d = *instance;
        if (!acquired) {
            XrSwapchainImageAcquireInfo acquire{XR_TYPE_SWAPCHAIN_IMAGE_ACQUIRE_INFO};
            if (XR_FAILED(d.AcquireSwapchainImage(swapchain, &acquire, &pendingIndex))) return false;
            acquired = true;
        }
        XrSwapchainImageWaitInfo wait{XR_TYPE_SWAPCHAIN_IMAGE_WAIT_INFO}; wait.timeout = 0;
        XrResult ready = d.WaitSwapchainImage(swapchain, &wait);
        if (ready == XR_TIMEOUT_EXPIRED) return false; // never stall the game thread
        if (XR_FAILED(ready) || pendingIndex >= textures.size()) { disabled = true; return false; }
        ID3D11Resource* resource = textures[pendingIndex].Get();
        if (bridge) bridge->AcquireWrappedResources(&resource, 1);
        context->UpdateSubresource(resource, 0, nullptr, pixels.data(), Width * 4, 0);
        if (bridge) bridge->ReleaseWrappedResources(&resource, 1);
        context->Flush();
        XrSwapchainImageReleaseInfo release{XR_TYPE_SWAPCHAIN_IMAGE_RELEASE_INFO};
        if (XR_FAILED(d.ReleaseSwapchainImage(swapchain, &release))) { disabled = true; return false; }
        acquired = false; uploaded = true; lastSequence = frame.sequence;
        return true;
    }
    ~Session() {
        textures.clear();
        if (swapchain) instance->DestroySwapchain(swapchain);
        for (XrSpace space : {view, local, stage, hands[0], hands[1]}) if (space) instance->DestroySpace(space);
        if (shared) UnmapViewOfFile(shared);
        if (mapping) CloseHandle(mapping); if (gate) CloseHandle(gate);
    }
};

std::mutex registry;
std::unordered_map<XrInstance, std::shared_ptr<Instance>> instances;
std::unordered_map<XrSession, std::shared_ptr<Session>> sessions;
std::shared_ptr<Instance> Find(XrInstance handle) { std::lock_guard<std::mutex> lock(registry); auto it = instances.find(handle); return it == instances.end() ? nullptr : it->second; }
std::shared_ptr<Session> Find(XrSession handle) { std::lock_guard<std::mutex> lock(registry); auto it = sessions.find(handle); return it == sessions.end() ? nullptr : it->second; }

XrQuaternionf Rotation(float pitch, float yaw, float roll) {
    constexpr float halfRadians = 3.14159265358979323846f / 360.f;
    float x = pitch * halfRadians, y = yaw * halfRadians, z = roll * halfRadians;
    float cx = cosf(x), sx = sinf(x), cy = cosf(y), sy = sinf(y), cz = cosf(z), sz = sinf(z);
    return {sx * cy * cz + cx * sy * sz, cx * sy * cz - sx * cy * sz,
        cx * cy * sz - sx * sy * cz, cx * cy * cz + sx * sy * sz};
}

XrVector3f CenterInView(const XrPosef& anchor, const XrVector3f& offset) {
    // Rotate the panel's center offset by its anchor pose, then translate into VIEW.
    const auto& q = anchor.orientation;
    XrVector3f cross{q.y * offset.z - q.z * offset.y, q.z * offset.x - q.x * offset.z, q.x * offset.y - q.y * offset.x};
    XrVector3f second{q.y * cross.z - q.z * cross.y, q.z * cross.x - q.x * cross.z, q.x * cross.y - q.y * cross.x};
    return {anchor.position.x + offset.x + 2 * (q.w * cross.x + second.x),
        anchor.position.y + offset.y + 2 * (q.w * cross.y + second.y),
        anchor.position.z + offset.z + 2 * (q.w * cross.z + second.z)};
}

bool WithinLookCone(const XrVector3f& center, float degrees = 15) {
    if (!std::isfinite(degrees) || degrees < 1 || degrees > 90) return false;
    float cosine = cosf(degrees * 3.14159265358979323846f / 180.f);
    float distanceSquared = center.x * center.x + center.y * center.y + center.z * center.z;
    return std::isfinite(distanceSquared) && distanceSquared > 1e-8f && center.z < 0 &&
        -center.z / sqrtf(distanceSquared) >= cosine - 1e-6f;
}

XrResult XRAPI_CALL EndFrame(XrSession handle, const XrFrameEndInfo* info) {
    auto s = Find(handle); if (!s) return XR_ERROR_HANDLE_INVALID;
    std::lock_guard<std::mutex> lock(s->mutex);
    auto& d = *s->instance;
    if (!info || !info->layerCount || !info->layers) return d.EndFrame(handle, info);
    try {
        if (!s->ReadFrame()) { if (s->shared) s->Status(1); return d.EndFrame(handle, info); }
        if (s->disabled) { s->Status(6); return d.EndFrame(handle, info); }
        if (!s->device || !s->context) { s->Status(2); return d.EndFrame(handle, info); }
        if (info->layerCount >= s->maxLayers) { s->Status(5); return d.EndFrame(handle, info); }
        XrSpace space = s->view;
        if (s->frame.anchor == 1 || s->frame.anchor == 2) {
            int index = s->frame.anchor - 1;
            XrActionStateGetInfo get{XR_TYPE_ACTION_STATE_GET_INFO}; get.action = d.pose; get.subactionPath = d.hands[index];
            XrActionStatePose state{XR_TYPE_ACTION_STATE_POSE};
            XrSpaceLocation location{XR_TYPE_SPACE_LOCATION};
            constexpr XrSpaceLocationFlags valid = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
            if (!s->attached || !s->synced || !s->hands[index] || !s->local ||
                XR_FAILED(d.GetActionStatePose(handle, &get, &state)) || !state.isActive ||
                XR_FAILED(d.LocateSpace(s->hands[index], s->local, info->displayTime, &location)) || (location.locationFlags & valid) != valid) {
                s->Status(4); return d.EndFrame(handle, info);
            }
            space = s->hands[index];
        }
        if (s->frame.anchor == 3) {
            XrSpaceLocation location{XR_TYPE_SPACE_LOCATION};
            constexpr XrSpaceLocationFlags valid = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
            if (!s->stage || !s->view || XR_FAILED(d.LocateSpace(s->stage, s->view, info->displayTime, &location)) || (location.locationFlags & valid) != valid) {
                s->Status(8); return d.EndFrame(handle, info);
            }
            space = s->stage;
        }
        if (!space) return d.EndFrame(handle, info);
        if (s->lookToShow) {
            XrVector3f center{s->frame.x, s->frame.y, s->frame.z};
            if (space != s->view) {
                XrSpaceLocation relative{XR_TYPE_SPACE_LOCATION};
                constexpr XrSpaceLocationFlags valid = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT;
                if (!s->view || XR_FAILED(d.LocateSpace(space, s->view, info->displayTime, &relative)) || (relative.locationFlags & valid) != valid) {
                    s->Status(4); return d.EndFrame(handle, info);
                }
                center = CenterInView(relative.pose, center);
            }
            if (!WithinLookCone(center, s->lookAngleDegrees)) { s->Status(7); return d.EndFrame(handle, info); }
        }
        if (!s->CreateImages()) { s->disabled = true; s->Status(6); return d.EndFrame(handle, info); }
        if (!s->Upload()) { s->Status(s->disabled ? 6 : 1); return d.EndFrame(handle, info); }
        XrCompositionLayerQuad quad{XR_TYPE_COMPOSITION_LAYER_QUAD};
        quad.layerFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT | XR_COMPOSITION_LAYER_UNPREMULTIPLIED_ALPHA_BIT;
        quad.space = space; quad.eyeVisibility = XR_EYE_VISIBILITY_BOTH;
        quad.subImage.swapchain = s->swapchain; quad.subImage.imageRect.extent = {Width, Height};
        quad.pose.position = {s->frame.x, s->frame.y, s->frame.z};
        quad.pose.orientation = Rotation(s->frame.pitch, s->frame.yaw, s->frame.roll);
        quad.size = {s->frame.panelWidth, s->frame.panelWidth * Height / Width};
        std::vector<const XrCompositionLayerBaseHeader*> layers(info->layers, info->layers + info->layerCount);
        layers.push_back(reinterpret_cast<const XrCompositionLayerBaseHeader*>(&quad));
        XrFrameEndInfo frame = *info; frame.layerCount = static_cast<uint32_t>(layers.size()); frame.layers = layers.data();
        XrResult result = d.EndFrame(handle, &frame);
        if (XR_FAILED(result)) { s->disabled = true; LogResult("Game xrEndFrame rejected added overlay", result); }
        s->Status(XR_SUCCEEDED(result) ? 3 : 6);
        // Do not submit the same frame twice on failure: xrEndFrame consumes frame state.
        return result;
    } catch (...) { s->disabled = true; s->Status(6); return d.EndFrame(handle, info); }
}

XrResult XRAPI_CALL CreateSession(XrInstance handle, const XrSessionCreateInfo* info, XrSession* session) {
    auto d = Find(handle); if (!d) return XR_ERROR_HANDLE_INVALID;
    XrResult result = d->CreateSession(handle, info, session);
    LogResult("Game xrCreateSession", result);
    if (XR_SUCCEEDED(result)) {
        auto s = std::make_shared<Session>(); s->instance = d; s->handle = *session;
        try {
            s->Initialize(info);
        } catch (...) { s->disabled = true; Log("Overlay session initialization failed."); }
        std::lock_guard<std::mutex> lock(registry); sessions[*session] = s;
    }
    return result;
}
XrResult XRAPI_CALL DestroySession(XrSession handle) {
    auto s = Find(handle); if (!s) return XR_ERROR_HANDLE_INVALID;
    auto d = s->instance;
    { std::lock_guard<std::mutex> lock(registry); sessions.erase(handle); }
    s.reset(); return d->DestroySession(handle);
}
XrResult XRAPI_CALL DestroyInstance(XrInstance handle) {
    auto d = Find(handle); if (!d) return XR_ERROR_HANDLE_INVALID;
    { std::lock_guard<std::mutex> lock(registry);
        for (auto it = sessions.begin(); it != sessions.end();) if (it->second->instance == d) it = sessions.erase(it); else ++it;
        instances.erase(handle);
    }
    if (d->actions) d->DestroyActionSet(d->actions);
    return d->DestroyInstance(handle);
}
XrResult XRAPI_CALL SuggestInteractionProfileBindings(XrInstance handle, const XrInteractionProfileSuggestedBinding* info) {
    auto d = Find(handle); if (!d) return XR_ERROR_HANDLE_INVALID;
    if (!info || !d->ready || std::find(d->profiles.begin(), d->profiles.end(), info->interactionProfile) == d->profiles.end())
        return d->SuggestInteractionProfileBindings(handle, info);
    try {
        std::vector<XrActionSuggestedBinding> bindings;
        if (info->countSuggestedBindings) bindings.assign(info->suggestedBindings, info->suggestedBindings + info->countSuggestedBindings);
        bindings.push_back({d->pose, d->gripBindings[0]}); bindings.push_back({d->pose, d->gripBindings[1]});
        auto copy = *info; copy.countSuggestedBindings = static_cast<uint32_t>(bindings.size()); copy.suggestedBindings = bindings.data();
        XrResult result = d->SuggestInteractionProfileBindings(handle, &copy);
        return XR_FAILED(result) ? d->SuggestInteractionProfileBindings(handle, info) : result;
    } catch (...) { return d->SuggestInteractionProfileBindings(handle, info); }
}
XrResult XRAPI_CALL AttachSessionActionSets(XrSession handle, const XrSessionActionSetsAttachInfo* info) {
    auto s = Find(handle); if (!s) return XR_ERROR_HANDLE_INVALID;
    std::lock_guard<std::mutex> lock(s->mutex); auto& d = *s->instance;
    if (!info || !d.ready) return d.AttachSessionActionSets(handle, info);
    try {
        std::vector<XrActionSet> sets;
        if (info->countActionSets) sets.assign(info->actionSets, info->actionSets + info->countActionSets);
        sets.push_back(d.actions);
        auto copy = *info; copy.countActionSets = static_cast<uint32_t>(sets.size()); copy.actionSets = sets.data();
        XrResult result = d.AttachSessionActionSets(handle, &copy);
        s->attached = XR_SUCCEEDED(result);
        return s->attached ? result : d.AttachSessionActionSets(handle, info);
    } catch (...) { return d.AttachSessionActionSets(handle, info); }
}
XrResult XRAPI_CALL SyncActions(XrSession handle, const XrActionsSyncInfo* info) {
    auto s = Find(handle); if (!s) return XR_ERROR_HANDLE_INVALID;
    std::lock_guard<std::mutex> lock(s->mutex); auto& d = *s->instance;
    if (!info || !s->attached) return d.SyncActions(handle, info);
    try {
        std::vector<XrActiveActionSet> sets;
        if (info->countActiveActionSets) sets.assign(info->activeActionSets, info->activeActionSets + info->countActiveActionSets);
        sets.push_back({d.actions, XR_NULL_PATH});
        auto copy = *info; copy.countActiveActionSets = static_cast<uint32_t>(sets.size()); copy.activeActionSets = sets.data();
        XrResult result = d.SyncActions(handle, &copy);
        s->synced = result == XR_SUCCESS;
        return XR_FAILED(result) ? d.SyncActions(handle, info) : result;
    } catch (...) { return d.SyncActions(handle, info); }
}

XrResult XRAPI_CALL GetInstanceProcAddr(XrInstance handle, const char* name, PFN_xrVoidFunction* function) {
    auto d = Find(handle); if (!d) return XR_ERROR_HANDLE_INVALID;
    XrResult result = d->get(handle, name, function);
    if (XR_FAILED(result) || !name || !function) return result;
#define HOOK(n) if (!strcmp(name, "xr" #n)) *function = reinterpret_cast<PFN_xrVoidFunction>(n);
    HOOK(GetInstanceProcAddr) HOOK(DestroyInstance)
    if (d->active) {
        HOOK(CreateSession) HOOK(DestroySession) HOOK(EndFrame)
        HOOK(SuggestInteractionProfileBindings) HOOK(AttachSessionActionSets) HOOK(SyncActions)
    }
#undef HOOK
    return result;
}
XrResult XRAPI_CALL CreateApiLayerInstance(const XrInstanceCreateInfo* info, const XrApiLayerCreateInfo* chain, XrInstance* handle) {
    if (!info || !chain || !chain->nextInfo || !handle) return XR_ERROR_INITIALIZATION_FAILED;
    char message[256]; sprintf_s(message, "Overlay layer 0.4.3-alpha: creating instance for %.120s; requested API %u.%u.%u",
        info->applicationInfo.applicationName, XR_VERSION_MAJOR(info->applicationInfo.apiVersion), XR_VERSION_MINOR(info->applicationInfo.apiVersion), XR_VERSION_PATCH(info->applicationInfo.apiVersion)); Log(message);
    auto next = chain->nextInfo;
    auto copy = *chain; copy.nextInfo = next->next;
    XrResult result = next->nextCreateApiLayerInstance(info, &copy, handle);
    if (XR_FAILED(result)) { LogResult("Downstream xrCreateInstance failed", result); return result; }
    try {
        auto d = std::make_shared<Instance>(); d->handle = *handle; d->get = next->nextGetInstanceProcAddr;
        bool dispatchReady = true;
#define LOAD(n) { XrResult load = d->get(*handle, "xr" #n, reinterpret_cast<PFN_xrVoidFunction*>(&d->n)); if (XR_FAILED(load) || !d->n) { LogResult("Resolve xr" #n " failed; overlay will stay passive", load); dispatchReady = false; } }
        FUNCTIONS(LOAD)
#undef LOAD
        d->active = dispatchReady && RequestedByHost();
        if (d->active) {
            try { d->SetupActions(); }
            catch (...) { d->active = false; Log("Overlay action initialization failed; forwarding game without overlays."); }
        }
        std::lock_guard<std::mutex> lock(registry); instances[*handle] = d;
        Log(d->active ? "Overlay layer loaded (0.4.3-alpha), host enabled." : "Overlay layer loaded passively: VD Unlock overlays are disabled or app is closed.");
        return result;
    } catch (...) { Log("Exception during overlay instance initialization."); return XR_ERROR_INITIALIZATION_FAILED; }
}
} // namespace

extern "C" __declspec(dllexport) XrResult XRAPI_CALL xrNegotiateLoaderApiLayerInterface(
    const XrNegotiateLoaderInfo* loader, const char* name, XrNegotiateApiLayerRequest* request) {
    if (!loader || !request || !name || strcmp(name, LayerName) || loader->structVersion != XR_LOADER_INFO_STRUCT_VERSION ||
        request->structVersion != XR_API_LAYER_INFO_STRUCT_VERSION || loader->minInterfaceVersion > 1 || loader->maxInterfaceVersion < 1 ||
        XR_VERSION_MAJOR(loader->minApiVersion) > 1) return XR_ERROR_INITIALIZATION_FAILED;
    XrVersion agreed = std::min(loader->maxApiVersion, XR_CURRENT_API_VERSION);
    if (agreed < loader->minApiVersion || XR_VERSION_MAJOR(agreed) != 1) { Log("Loader negotiation rejected: no common OpenXR API version."); return XR_ERROR_INITIALIZATION_FAILED; }
    request->layerInterfaceVersion = 1; request->layerApiVersion = agreed;
    request->getInstanceProcAddr = GetInstanceProcAddr; request->createApiLayerInstance = CreateApiLayerInstance;
    Log("Overlay 0.4.3-alpha: loader negotiation accepted.");
    return XR_SUCCESS;
}
