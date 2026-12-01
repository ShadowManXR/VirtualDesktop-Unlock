#define VD_OVERLAY_TEST
#include "OverlayLayer.cpp"
#include <dxgi1_4.h>
#include <iostream>
#include <stdexcept>

namespace {
int checks = 0;
void Check(bool value, const char* name) { if (!value) throw std::runtime_error(name); ++checks; std::cout << "PASS " << name << '\n'; }
template<class T> T Handle(uintptr_t value) { return reinterpret_cast<T>(value); }
ComPtr<ID3D11Device> mockDevice;
ComPtr<ID3D12Device> mockDevice12;
std::vector<ComPtr<ID3D11Texture2D>> mockImages;
std::vector<ComPtr<ID3D12Resource>> mockImages12;
uint32_t submitted = 0, releases = 0, waits = 0, attachedSets = 0, syncedSets = 0;
bool timeout = false, poseActive = true, bound = false;
bool missingDispatch = false;
XrPosef controllerPose{{0, 0, 0, 1}, {0, 0, 0}};
XrCompositionLayerQuad submittedQuad{};
XrResult XRAPI_CALL Formats(XrSession, uint32_t capacity, uint32_t* count, int64_t* formats) {
    *count = 1; if (capacity) formats[0] = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB; return XR_SUCCESS;
}
XrResult XRAPI_CALL MakeSwapchain(XrSession, const XrSwapchainCreateInfo* info, XrSwapchain* output) {
    if (info->width != Width || info->height != Height) return XR_ERROR_VALIDATION_FAILURE;
    *output = Handle<XrSwapchain>(30);
    if (mockDevice12) {
        D3D12_HEAP_PROPERTIES heap{}; heap.Type = D3D12_HEAP_TYPE_DEFAULT;
        D3D12_RESOURCE_DESC desc{}; desc.Dimension = D3D12_RESOURCE_DIMENSION_TEXTURE2D;
        desc.Width = Width; desc.Height = Height; desc.DepthOrArraySize = desc.MipLevels = 1;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB; desc.SampleDesc.Count = 1; desc.Flags = D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
        ComPtr<ID3D12Resource> texture;
        if (FAILED(mockDevice12->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &desc, D3D12_RESOURCE_STATE_RENDER_TARGET, nullptr, IID_PPV_ARGS(&texture)))) return XR_ERROR_RUNTIME_FAILURE;
        mockImages12.push_back(texture);
    } else {
        D3D11_TEXTURE2D_DESC desc{}; desc.Width = Width; desc.Height = Height; desc.MipLevels = desc.ArraySize = 1;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM_SRGB; desc.SampleDesc.Count = 1; desc.BindFlags = D3D11_BIND_RENDER_TARGET;
        ComPtr<ID3D11Texture2D> texture;
        if (FAILED(mockDevice->CreateTexture2D(&desc, nullptr, &texture))) return XR_ERROR_RUNTIME_FAILURE;
        mockImages.push_back(texture);
    }
    return XR_SUCCESS;
}
XrResult XRAPI_CALL Images(XrSwapchain, uint32_t capacity, uint32_t* count, XrSwapchainImageBaseHeader* images) {
    *count = 1;
    if (capacity) {
        if (mockDevice12) reinterpret_cast<XrSwapchainImageD3D12KHR*>(images)[0].texture = mockImages12[0].Get();
        else reinterpret_cast<XrSwapchainImageD3D11KHR*>(images)[0].texture = mockImages[0].Get();
    }
    return XR_SUCCESS;
}
XrResult XRAPI_CALL Acquire(XrSwapchain, const XrSwapchainImageAcquireInfo*, uint32_t* index) { *index = 0; return XR_SUCCESS; }
XrResult XRAPI_CALL Wait(XrSwapchain, const XrSwapchainImageWaitInfo* info) { ++waits; Check(info->timeout == 0, "Swapchain wait is nonblocking"); return timeout ? XR_TIMEOUT_EXPIRED : XR_SUCCESS; }
XrResult XRAPI_CALL Release(XrSwapchain, const XrSwapchainImageReleaseInfo*) { ++releases; return XR_SUCCESS; }
XrResult XRAPI_CALL DropSwapchain(XrSwapchain) { mockImages.clear(); mockImages12.clear(); return XR_SUCCESS; }
XrResult XRAPI_CALL DropSpace(XrSpace) { return XR_SUCCESS; }
XrResult XRAPI_CALL Frame(XrSession, const XrFrameEndInfo* info) {
    submitted = info->layerCount;
    if (submitted == 2) submittedQuad = *reinterpret_cast<const XrCompositionLayerQuad*>(info->layers[1]);
    return XR_SUCCESS;
}
XrResult XRAPI_CALL DropInstance(XrInstance) { return XR_SUCCESS; }
XrResult XRAPI_CALL NextCreate(const XrInstanceCreateInfo*, const XrApiLayerCreateInfo*, XrInstance* output) { *output = Handle<XrInstance>(100); return XR_SUCCESS; }
XrResult XRAPI_CALL NextGet(XrInstance, const char* name, PFN_xrVoidFunction* function) {
    if (missingDispatch && !strcmp(name, "xrCreateAction")) { *function = nullptr; return XR_ERROR_FUNCTION_UNSUPPORTED; }
    *function = !strcmp(name, "xrDestroyInstance") ? reinterpret_cast<PFN_xrVoidFunction>(DropInstance) : reinterpret_cast<PFN_xrVoidFunction>(Frame);
    return XR_SUCCESS;
}
XrResult XRAPI_CALL Attach(XrSession, const XrSessionActionSetsAttachInfo* info) { attachedSets = info->countActionSets; return XR_SUCCESS; }
XrResult XRAPI_CALL Sync(XrSession, const XrActionsSyncInfo* info) { syncedSets = info->countActiveActionSets; return XR_SUCCESS; }
XrResult XRAPI_CALL Pose(XrSession, const XrActionStateGetInfo*, XrActionStatePose* pose) { pose->isActive = poseActive; return XR_SUCCESS; }
XrResult XRAPI_CALL Locate(XrSpace, XrSpace, XrTime, XrSpaceLocation* pose) { pose->locationFlags = XR_SPACE_LOCATION_POSITION_VALID_BIT | XR_SPACE_LOCATION_ORIENTATION_VALID_BIT; pose->pose = controllerPose; return XR_SUCCESS; }
XrResult XRAPI_CALL Bind(XrInstance, const XrInteractionProfileSuggestedBinding* info) { bound = info->countSuggestedBindings == 3; return XR_SUCCESS; }
std::shared_ptr<Session> MakeSession(bool d12) {
    auto d = std::make_shared<Instance>(); d->handle = Handle<XrInstance>(1);
    d->EnumerateSwapchainFormats = Formats; d->CreateSwapchain = MakeSwapchain; d->EnumerateSwapchainImages = Images;
    d->AcquireSwapchainImage = Acquire; d->WaitSwapchainImage = Wait; d->ReleaseSwapchainImage = Release;
    d->DestroySwapchain = DropSwapchain; d->DestroySpace = DropSpace; d->EndFrame = Frame;
    d->AttachSessionActionSets = Attach; d->SyncActions = Sync; d->GetActionStatePose = Pose; d->LocateSpace = Locate;
    d->SuggestInteractionProfileBindings = Bind;
    d->active = d->ready = true; d->actions = Handle<XrActionSet>(4); d->pose = Handle<XrAction>(5); d->hands = {6, 7}; d->profiles = {8}; d->gripBindings = {9, 10};
    auto s = std::make_shared<Session>(); s->instance = d; s->handle = Handle<XrSession>(2);
    s->maxLayers = 16; s->view = Handle<XrSpace>(3); s->local = Handle<XrSpace>(11); s->stage = Handle<XrSpace>(14); s->hands = {Handle<XrSpace>(12), Handle<XrSpace>(13)};
    if (d12) {
        ComPtr<IDXGIFactory4> factory; ComPtr<IDXGIAdapter> adapter;
        Check(SUCCEEDED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))), "DXGI factory created");
        Check(SUCCEEDED(factory->EnumWarpAdapter(IID_PPV_ARGS(&adapter))), "WARP adapter available");
        Check(SUCCEEDED(D3D12CreateDevice(adapter.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&mockDevice12))), "D3D12 WARP device created");
        D3D12_COMMAND_QUEUE_DESC desc{}; desc.Type = D3D12_COMMAND_LIST_TYPE_DIRECT;
        Check(SUCCEEDED(mockDevice12->CreateCommandQueue(&desc, IID_PPV_ARGS(&s->queue))), "D3D12 queue created");
        IUnknown* queues[] = {s->queue.Get()};
        Check(SUCCEEDED(D3D11On12CreateDevice(mockDevice12.Get(), D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, queues, 1, 0, &s->device, &s->context, nullptr)), "D3D11-on-12 bridge created");
        s->device.As(&s->bridge);
    } else {
        Check(SUCCEEDED(D3D11CreateDevice(nullptr, D3D_DRIVER_TYPE_WARP, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT, nullptr, 0, D3D11_SDK_VERSION, &mockDevice, nullptr, &s->context)), "D3D11 WARP device created");
        s->device = mockDevice;
    }
    instances[d->handle] = d; sessions[s->handle] = s; return s;
}

void VerifyPixels(const std::shared_ptr<Session>& s, bool d12) {
    if (!d12) {
        D3D11_TEXTURE2D_DESC desc{}; mockImages[0]->GetDesc(&desc);
        desc.Usage = D3D11_USAGE_STAGING; desc.BindFlags = 0; desc.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
        ComPtr<ID3D11Texture2D> staging;
        Check(SUCCEEDED(mockDevice->CreateTexture2D(&desc, nullptr, &staging)), "D3D11 readback created");
        s->context->CopyResource(staging.Get(), mockImages[0].Get());
        D3D11_MAPPED_SUBRESOURCE data{};
        Check(SUCCEEDED(s->context->Map(staging.Get(), 0, D3D11_MAP_READ, 0, &data)), "D3D11 overlay image readable");
        bool correct = static_cast<uint8_t*>(data.pData)[0] == 128 && static_cast<uint8_t*>(data.pData)[3] == 128;
        s->context->Unmap(staging.Get(), 0);
        Check(correct, "D3D11 texture contains captured pixels");
        return;
    }
    auto desc = mockImages12[0]->GetDesc();
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{}; UINT64 size{};
    mockDevice12->GetCopyableFootprints(&desc, 0, 1, 0, &footprint, nullptr, nullptr, &size);
    D3D12_HEAP_PROPERTIES heap{}; heap.Type = D3D12_HEAP_TYPE_READBACK;
    D3D12_RESOURCE_DESC buffer{}; buffer.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; buffer.Width = size;
    buffer.Height = 1; buffer.DepthOrArraySize = buffer.MipLevels = 1; buffer.SampleDesc.Count = 1; buffer.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
    ComPtr<ID3D12Resource> readback;
    Check(SUCCEEDED(mockDevice12->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &buffer, D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readback))), "D3D12 readback created");
    ComPtr<ID3D12CommandAllocator> allocator; ComPtr<ID3D12GraphicsCommandList> list;
    Check(SUCCEEDED(mockDevice12->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&allocator))), "D3D12 readback allocator created");
    Check(SUCCEEDED(mockDevice12->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr, IID_PPV_ARGS(&list))), "D3D12 readback commands created");
    D3D12_RESOURCE_BARRIER barrier{}; barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
    barrier.Transition = {mockImages12[0].Get(), D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE};
    list->ResourceBarrier(1, &barrier);
    D3D12_TEXTURE_COPY_LOCATION source{}; source.pResource = mockImages12[0].Get(); source.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
    D3D12_TEXTURE_COPY_LOCATION target{}; target.pResource = readback.Get(); target.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT; target.PlacedFootprint = footprint;
    list->CopyTextureRegion(&target, 0, 0, 0, &source, nullptr);
    std::swap(barrier.Transition.StateBefore, barrier.Transition.StateAfter); list->ResourceBarrier(1, &barrier);
    list->Close(); ID3D12CommandList* commands[] = {list.Get()}; s->queue->ExecuteCommandLists(1, commands);
    ComPtr<ID3D12Fence> fence; Check(SUCCEEDED(mockDevice12->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence))), "D3D12 readback fence created");
    HANDLE event = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    s->queue->Signal(fence.Get(), 1); fence->SetEventOnCompletion(1, event);
    Check(WaitForSingleObject(event, 5000) == WAIT_OBJECT_0, "D3D12 GPU copy completes"); CloseHandle(event);
    void* pixels{}; D3D12_RANGE range{0, 4};
    Check(SUCCEEDED(readback->Map(0, &range, &pixels)), "D3D12 overlay image readable");
    bool correct = static_cast<uint8_t*>(pixels)[0] == 128 && static_cast<uint8_t*>(pixels)[3] == 128;
    D3D12_RANGE written{0, 0}; readback->Unmap(0, &written);
    Check(correct, "D3D12 texture contains captured pixels");
}
}

int main() {
    try {
        XrNegotiateLoaderInfo loader{}; loader.structVersion = XR_LOADER_INFO_STRUCT_VERSION; loader.minInterfaceVersion = 1; loader.maxInterfaceVersion = 1; loader.minApiVersion = XR_MAKE_VERSION(1, 0, 0); loader.maxApiVersion = XR_CURRENT_API_VERSION;
        XrNegotiateApiLayerRequest request{}; request.structVersion = XR_API_LAYER_INFO_STRUCT_VERSION;
        Check(xrNegotiateLoaderApiLayerInterface(&loader, LayerName, &request) == XR_SUCCESS && request.getInstanceProcAddr && request.createApiLayerInstance, "Loader negotiation exports valid entry points");
        Check(xrNegotiateLoaderApiLayerInterface(&loader, "other", &request) == XR_ERROR_INITIALIZATION_FAILED, "Unrelated layer negotiation rejected");
        loader.minApiVersion = XR_MAKE_VERSION(1, 1, 0);
        Check(xrNegotiateLoaderApiLayerInterface(&loader, LayerName, &request) == XR_SUCCESS && request.layerApiVersion >= loader.minApiVersion, "OpenXR 1.1 loader negotiation preserves supported API version");
        auto gate = CreateMutexW(nullptr, FALSE, MutexName);
        auto mapping = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, HeaderSize + PixelBytes, MappingName);
        auto shared = static_cast<uint8_t*>(MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, 0));
        Check(gate && mapping && shared, "Local transport created");
        FrameHeader header{}; header.magic = 0x56444F31; header.enabled = 1; header.width = Width; header.height = Height;
        header.z = -.8f; header.panelWidth = .7f; header.sequence = 1;
        auto publish = [&] { header.heartbeat = GetTickCount64(); memcpy(shared, &header, sizeof(header)); memset(shared + HeaderSize, 128, PixelBytes); };
        header.enabled = 0; header.requestedEnabled = 1; publish();
        Check(RequestedByHost(), "Enabled host activates layer even before capture source becomes available");
        header.requestedEnabled = 0; publish(); Check(!RequestedByHost(), "Disabled host leaves future game instances passive");
        XrInstanceCreateInfo instanceInfo{XR_TYPE_INSTANCE_CREATE_INFO}; instanceInfo.applicationInfo.apiVersion = XR_MAKE_VERSION(1, 0, 34);
        XrApiLayerNextInfo next{}; next.nextGetInstanceProcAddr = NextGet; next.nextCreateApiLayerInstance = NextCreate;
        XrApiLayerCreateInfo chain{}; chain.nextInfo = &next;
        XrInstance created{};
        Check(CreateApiLayerInstance(&instanceInfo, &chain, &created) == XR_SUCCESS && !Find(created)->active,
            "Disabled feature creates a passive instance without overlay actions");
        PFN_xrVoidFunction forwarded{}; GetInstanceProcAddr(created, "xrEndFrame", &forwarded);
        Check(forwarded == reinterpret_cast<PFN_xrVoidFunction>(Frame), "Passive layer returns original game frame function");
        DestroyInstance(created);
        header.requestedEnabled = 1; publish(); missingDispatch = true;
        Check(CreateApiLayerInstance(&instanceInfo, &chain, &created) == XR_SUCCESS && !Find(created)->active,
            "Missing overlay functions leave game initialization successful and passive");
        DestroyInstance(created); missingDispatch = false; header.requestedEnabled = 0; publish();
        XrCompositionLayerProjection projection{XR_TYPE_COMPOSITION_LAYER_PROJECTION};
        const XrCompositionLayerBaseHeader* layers[] = {reinterpret_cast<const XrCompositionLayerBaseHeader*>(&projection)};
        XrFrameEndInfo frame{XR_TYPE_FRAME_END_INFO}; frame.layerCount = 1; frame.layers = layers; frame.displayTime = 100;
        for (bool d12 : {false, true}) {
            auto s = MakeSession(d12); header.anchor = 0; header.enabled = 1; ++header.sequence; publish();
            Check(EndFrame(s->handle, &frame) == XR_SUCCESS && submitted == 2, d12 ? "D3D12 overlay submitted over game frame" : "D3D11 overlay submitted over game frame");
            VerifyPixels(s, d12);
            Check(submittedQuad.space == s->view && submittedQuad.pose.position.z == -.8f && submittedQuad.size.width == .7f, "Headset anchor and placement preserved");
            constexpr XrCompositionLayerFlags alphaFlags = XR_COMPOSITION_LAYER_BLEND_TEXTURE_SOURCE_ALPHA_BIT | XR_COMPOSITION_LAYER_UNPREMULTIPLIED_ALPHA_BIT;
            Check((submittedQuad.layerFlags & alphaFlags) == alphaFlags, "Overlay uses straight source-alpha blending over the game");
            Check(frame.layerCount == 1 && frame.layers == layers, "Original game frame untouched");
            header.anchor = 3; publish(); EndFrame(s->handle, &frame);
            Check(submitted == 2 && submittedQuad.space == s->stage, "Play-area anchor submits in STAGE space independently of the headset");
            auto stage = s->stage; s->stage = XR_NULL_HANDLE; EndFrame(s->handle, &frame);
            Check(submitted == 1 && s->lastStatus == 8, "Missing play-area space hides the panel and forwards the game unchanged");
            s->stage = stage; header.anchor = 0; publish();
            uint32_t before = releases; EndFrame(s->handle, &frame); Check(releases == before, "Unchanged image reuses released swapchain image");
            header.enabled = 0; publish(); EndFrame(s->handle, &frame); Check(submitted == 1, "Disable immediately forwards game frame without overlay");
            header.enabled = 1; publish(); reinterpret_cast<FrameHeader*>(shared)->heartbeat = GetTickCount64() - 3000;
            EndFrame(s->handle, &frame); Check(submitted == 1, "Stale producer hides overlay");
            publish(); s->maxLayers = 1; EndFrame(s->handle, &frame); Check(submitted == 1 && s->lastStatus == 5, "Runtime composition layer limit respected"); s->maxLayers = 16;
            header.anchor = 1; publish(); EndFrame(s->handle, &frame); Check(submitted == 1 && s->lastStatus == 4, "Untracked hand hides panel instead of leaving stale pose");
            XrActionSet gameSet = Handle<XrActionSet>(90);
            XrSessionActionSetsAttachInfo attach{XR_TYPE_SESSION_ACTION_SETS_ATTACH_INFO}; attach.countActionSets = 1; attach.actionSets = &gameSet;
            Check(AttachSessionActionSets(s->handle, &attach) == XR_SUCCESS && attachedSets == 2 && attach.countActionSets == 1, "Controller pose set appended without altering game action sets");
            XrActiveActionSet active{gameSet, XR_NULL_PATH}; XrActionsSyncInfo sync{XR_TYPE_ACTIONS_SYNC_INFO}; sync.countActiveActionSets = 1; sync.activeActionSets = &active;
            SyncActions(s->handle, &sync); Check(syncedSets == 2 && sync.countActiveActionSets == 1, "Controller pose synchronization preserves game sets");
            EndFrame(s->handle, &frame); Check(submitted == 2 && submittedQuad.space == s->hands[0], "Left controller anchor follows its action space");
            header.anchor = 2; publish(); EndFrame(s->handle, &frame); Check(submittedQuad.space == s->hands[1], "Right controller anchor follows its action space");
            uint32_t look = 1; memcpy(shared + 80, &look, sizeof(look));
            uint32_t uploadsBeforeLook = releases;
            controllerPose.position.x = .5f; EndFrame(s->handle, &frame);
            Check(submitted == 1 && s->lastStatus == 7, "Looking away from a controller panel hides the overlay");
            float angle = 45; memcpy(shared + 84, &angle, sizeof(angle)); EndFrame(s->handle, &frame);
            Check(submitted == 2 && releases == uploadsBeforeLook, "Increasing allowable deviation updates visibility without a new capture");
            angle = 15; memcpy(shared + 84, &angle, sizeof(angle)); EndFrame(s->handle, &frame);
            Check(submitted == 1, "Reducing allowable deviation hides an off-axis panel immediately");
            controllerPose.position.x = 0; EndFrame(s->handle, &frame);
            Check(submitted == 2 && releases == uploadsBeforeLook, "Head direction visibility updates without a new capture or GPU upload");
            header.anchor = 0; header.x = .3f; publish(); EndFrame(s->handle, &frame);
            Check(submitted == 1 && s->lastStatus == 7, "Headset-relative panel obeys its offset from headset forward");
            look = 0; memcpy(shared + 80, &look, sizeof(look)); EndFrame(s->handle, &frame);
            Check(submitted == 2, "Disabling look-to-show restores an off-axis panel immediately");
            header.x = 0; header.anchor = 2; publish();
            poseActive = false; EndFrame(s->handle, &frame); Check(submitted == 1, "Inactive controller hides panel"); poseActive = true;
            XrActionSuggestedBinding original{Handle<XrAction>(91), 92}; XrInteractionProfileSuggestedBinding binding{XR_TYPE_INTERACTION_PROFILE_SUGGESTED_BINDING};
            binding.interactionProfile = 8; binding.countSuggestedBindings = 1; binding.suggestedBindings = &original;
            SuggestInteractionProfileBindings(s->instance->handle, &binding); Check(bound && binding.countSuggestedBindings == 1, "Controller bindings survive game suggestions");
            header.anchor = 0; ++header.sequence; publish(); timeout = true; EndFrame(s->handle, &frame);
            Check(submitted == 1 && s->acquired, "Busy swapchain skips overlay without blocking game");
            timeout = false; EndFrame(s->handle, &frame); Check(submitted == 2 && !s->acquired, "Timed-out acquisition resumes correctly next frame");
            header.panelWidth = NAN; publish(); EndFrame(s->handle, &frame); Check(submitted == 1, "Invalid shared placement rejected"); header.panelWidth = .7f;
            sessions.clear(); instances.clear(); s.reset(); mockDevice.Reset(); mockDevice12.Reset();
        }
        auto q = Rotation(0, 90, 0); Check(std::abs(q.y - .70710678f) < .0001f && std::abs(q.w - .70710678f) < .0001f, "Rotation offsets use degrees and normalized quaternion");
        Check(WithinLookCone({0, 0, -1}, 10) && WithinLookCone({.17632698f, 0, -1}, 10) && WithinLookCone({0, .17632698f, -1}, 10), "Custom ten-degree cone includes its horizontal/vertical boundary");
        Check(!WithinLookCone({.177f, 0, -1}, 10) && !WithinLookCone({0, 0, 1}) && !WithinLookCone({0, 0, 0}) && !WithinLookCone({NAN, 0, -1}), "Look cone rejects outside angle, behind headset, zero distance and invalid coordinates");
        Check(WithinLookCone({.2679492f, 0, -1}) && !WithinLookCone({.269f, 0, -1}), "Default cone includes fifteen degrees and excludes larger deviations");
        Check(WithinLookCone({1, 0, -.001f}, 90) && !WithinLookCone({0, 0, -1}, 0) && !WithinLookCone({0, 0, -1}, NAN), "Viewing-angle limits are enforced");
        auto center = CenterInView({Rotation(0, 90, 0), {.8f, 0, -1}}, {0, 0, -.8f});
        Check(std::abs(center.x) < .0001f && std::abs(center.z + 1) < .0001f && WithinLookCone(center), "Controller rotation and translation transform panel center into headset space");
        UnmapViewOfFile(shared); CloseHandle(mapping); CloseHandle(gate);
        std::cout << checks << " overlay checks passed.\n"; return 0;
    } catch (const std::exception& e) { std::cerr << "FAIL " << e.what() << '\n'; return 1; }
}
