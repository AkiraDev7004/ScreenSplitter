// ============================================================================
//  ScreenSplitter compositor - capture + presentation
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
//
//  Frame path per virtual monitor:
//    IDXGIOutputDuplication (device on the adapter owning the virtual output)
//      -> shared keyed-mutex texture (or CPU staging copy as fallback)
//      -> CopySubresourceRegion into the back buffer at the rectangle's position
//  Every virtual monitor has exactly the pixel size of its rectangle, so no
//  scaling/filtering is involved - the copy is pixel exact and cheap.
//  The mouse pointer (delivered separately by DDA) is drawn with a tiny shader.
// ============================================================================
#include "Renderer.h"
#include <d3dcompiler.h>
#include <algorithm>
#include <windows.h>

#pragma comment(lib, "d3d11.lib")
#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "d3dcompiler.lib")

namespace ss
{
    namespace
    {
        const char* kShaderSource = R"(
cbuffer C : register(b0) { float4 rect; };
struct VSOut { float4 pos : SV_Position; float2 uv : TEXCOORD0; };
VSOut vs(uint id : SV_VertexID)
{
    float2 uv = float2(id & 1, id >> 1);
    VSOut o;
    o.pos = float4(lerp(rect.x, rect.z, uv.x), lerp(rect.y, rect.w, uv.y), 0, 1);
    o.uv = uv;
    return o;
}
Texture2D tex : register(t0);
SamplerState smp : register(s0);
float4 ps(VSOut i) : SV_Target { return tex.Sample(smp, i.uv); }

cbuffer P : register(b0) { float brightness; float contrast; float gamma; float saturation; };
float4 colour(VSOut i) : SV_Target
{
    float3 c = tex.Load(int3(i.pos.xy, 0)).rgb;
    c = lerp(dot(c, float3(0.2126, 0.7152, 0.0722)).xxx, c, saturation);
    c = saturate((c - 0.5) * contrast + 0.5 + brightness);
    return float4(pow(c, 1.0 / gamma), 1);
}
)";

        bool LuidEqual(const LUID& a, const LUID& b) { return a.LowPart == b.LowPart && a.HighPart == b.HighPart; }
        ULONGLONG QpcUs()
        {
            LARGE_INTEGER f, c;
            QueryPerformanceFrequency(&f);
            QueryPerformanceCounter(&c);
            return (ULONGLONG)(c.QuadPart / f.QuadPart * 1000000 + c.QuadPart % f.QuadPart * 1000000 / f.QuadPart);
        }
        LONGLONG LuidKey(const LUID& l) { return ((LONGLONG)l.HighPart << 32) | l.LowPart; }

        // D3DKMT_SCHEDULINGPRIORITYCLASS (d3dkmthk.h of the WDK)
        enum GpuClass { GpuNormal = 2, GpuHigh = 4, GpuRealtime = 5 };

        void EnablePrivilege(const wchar_t* name)
        {
            HANDLE token = nullptr;
            if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES, &token)) return;
            TOKEN_PRIVILEGES tp{ 1 };
            tp.Privileges[0].Attributes = SE_PRIVILEGE_ENABLED;
            if (LookupPrivilegeValueW(nullptr, name, &tp.Privileges[0].Luid)) AdjustTokenPrivileges(token, FALSE, &tp, 0, nullptr, nullptr);
            CloseHandle(token);
        }

        // The compositor needs the GPU for well below a millisecond per picture. A game that
        // uses the GPU completely makes even such a small job wait for the whole frame of the
        // game (measured with Rust on a GTX 1070: 31 ms instead of 1 ms), so only every second
        // or third picture arrives and all monitors stutter. The thread priority alone does not
        // help, it only counts within one class. In the realtime class Windows interrupts the
        // game for the moment the copy takes.
        void RaiseGpuPriority(IDXGIDevice* device)
        {
            using SetClass = LONG(WINAPI*)(HANDLE, int);
            using GetClass = LONG(WINAPI*)(HANDLE, int*);
            static const HMODULE gdi = GetModuleHandleW(L"gdi32.dll");
            static const auto setClass = gdi ? reinterpret_cast<SetClass>(GetProcAddress(gdi, "D3DKMTSetProcessSchedulingPriorityClass")) : nullptr;
            static const auto getClass = gdi ? reinterpret_cast<GetClass>(GetProcAddress(gdi, "D3DKMTGetProcessSchedulingPriorityClass")) : nullptr;
            EnablePrivilege(SE_INC_BASE_PRIORITY_NAME);

            LONG status = setClass ? setClass(GetCurrentProcess(), GpuRealtime) : -1;
            if (status != 0 && setClass)
            {
                SS_WARN(L"Realtime GPU class refused (0x%08lX), using high", status);
                status = setClass(GetCurrentProcess(), GpuHigh);
            }
            const HRESULT hr = device->SetGPUThreadPriority(7);
            int own = -1, dwm = -1;
            if (getClass)
            {
                getClass(GetCurrentProcess(), &own);
                DWORD pid = 0;
                if (HWND w = FindWindowW(L"Dwm", nullptr)) GetWindowThreadProcessId(w, &pid);
                if (HANDLE p = pid ? OpenProcess(PROCESS_QUERY_INFORMATION, FALSE, pid) : nullptr)
                {
                    getClass(p, &dwm);
                    CloseHandle(p);
                }
            }
            SS_INFO(L"GPU priority class %d (5 = realtime, status 0x%08lX), thread priority 0x%08lX, window manager of Windows: %d", own, status, hr, dwm);
        }
    }

    // ---------------------------------------------------------------- lifetime
    bool Renderer::Initialize(const ActiveLayout& layout, HWND window, std::wstring& error)
    {
        Shutdown();
        m_Layout = layout;
        m_Window = window;
        m_Width = (UINT)(layout.TargetDesktopRect.right - layout.TargetDesktopRect.left);
        m_Height = (UINT)(layout.TargetDesktopRect.bottom - layout.TargetDesktopRect.top);
        m_DeviceLost = false;
        m_ForcePresent = true;
        m_LastPresentUs = 0;

        HRESULT hr = CreateDXGIFactory2(0, IID_PPV_ARGS(&m_Factory));
        if (FAILED(hr)) { error = L"CreateDXGIFactory2: " + HrToString(hr); return false; }

        if (!CreateRenderDevice(error)) return false;
        if (!CreateSwapChain(error)) return false;
        if (!CreateCursorPipeline(error)) return false;

        for (const auto& m : layout.Monitors)
        {
            auto src = std::make_unique<CaptureSource>();
            src->Monitor = m;
            m_Sources.push_back(std::move(src));
        }
        for (auto& s : m_Sources) SetupSource(*s);
        return true;
    }

    void Renderer::Shutdown()
    {
        for (auto& s : m_Sources)
        {
            if (s->Duplication) s->Duplication->ReleaseFrame();
        }
        m_Sources.clear();
        m_CaptureDevices.clear();
        m_Cursor = CursorState{};
        m_Rtv.Reset();
        m_BackBuffer.Reset();
        m_SwapChain.Reset();
        m_SceneSrv.Reset(); m_SceneRtv.Reset(); m_Scene.Reset();
        m_ColourPs.Reset(); m_ColourConstants.Reset();
        m_Vs.Reset(); m_Ps.Reset(); m_Sampler.Reset(); m_Blend.Reset(); m_Constants.Reset();
        if (m_Context) { m_Context->ClearState(); m_Context->Flush(); }
        m_Context.Reset();
        m_Device1.Reset();
        m_Device.Reset();
        m_RenderAdapter.Reset();
        m_Factory.Reset();
    }

    // ------------------------------------------------------------ render device
    bool Renderer::CreateRenderDevice(std::wstring& error)
    {
        // Prefer the adapter that actually scans out the physical display.
        ComPtr<IDXGIAdapter1> adapter;
        for (UINT i = 0; !m_RenderAdapter && m_Factory->EnumAdapters1(i, &adapter) != DXGI_ERROR_NOT_FOUND; ++i)
        {
            ComPtr<IDXGIOutput> output;
            for (UINT j = 0; adapter->EnumOutputs(j, &output) != DXGI_ERROR_NOT_FOUND; ++j)
            {
                DXGI_OUTPUT_DESC desc{};
                output->GetDesc(&desc);
                if (_wcsicmp(desc.DeviceName, m_Layout.TargetGdiName.c_str()) == 0)
                {
                    m_RenderAdapter = adapter;
                    break;
                }
                output.Reset();
            }
            adapter.Reset();
        }
        if (!m_RenderAdapter)
        {
            ComPtr<IDXGIFactory4> f4;
            if (SUCCEEDED(m_Factory.As(&f4))) f4->EnumAdapterByLuid(m_Layout.TargetAdapterLuid, IID_PPV_ARGS(&m_RenderAdapter));
        }
        if (!m_RenderAdapter)
        {
            error = L"render adapter for " + m_Layout.TargetGdiName + L" not found";
            return false;
        }

        DXGI_ADAPTER_DESC1 ad{};
        m_RenderAdapter->GetDesc1(&ad);
        SS_INFO(L"Render adapter: %s (LUID %08X:%08X)", ad.Description, ad.AdapterLuid.HighPart, ad.AdapterLuid.LowPart);

        D3D_FEATURE_LEVEL levels[] = { D3D_FEATURE_LEVEL_11_1, D3D_FEATURE_LEVEL_11_0, D3D_FEATURE_LEVEL_10_1, D3D_FEATURE_LEVEL_10_0 };
        HRESULT hr = D3D11CreateDevice(m_RenderAdapter.Get(), D3D_DRIVER_TYPE_UNKNOWN, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                       levels, ARRAYSIZE(levels), D3D11_SDK_VERSION, &m_Device, nullptr, &m_Context);
        if (FAILED(hr)) { error = L"D3D11CreateDevice (render): " + HrToString(hr); return false; }
        m_Device.As(&m_Device1);

        ComPtr<IDXGIDevice> dxgiDevice;
        if (SUCCEEDED(m_Device.As(&dxgiDevice))) RaiseGpuPriority(dxgiDevice.Get());
        return true;
    }

    bool Renderer::CreateSwapChain(std::wstring& error)
    {
        DXGI_SWAP_CHAIN_DESC1 desc = {};
        desc.Width = m_Width;
        desc.Height = m_Height;
        desc.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        desc.SampleDesc.Count = 1;
        desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.BufferCount = 3;
        desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        desc.AlphaMode = DXGI_ALPHA_MODE_IGNORE;
        // Low latency: pictures are presented at once and replace an older one that is not on
        // the screen yet. Nothing ever waits for the previous picture.

        ComPtr<IDXGIFactory2> factory;
        m_RenderAdapter->GetParent(IID_PPV_ARGS(&factory));
        HRESULT hr = factory->CreateSwapChainForHwnd(m_Device.Get(), m_Window, &desc, nullptr, nullptr, &m_SwapChain);
        if (FAILED(hr)) { error = L"CreateSwapChainForHwnd: " + HrToString(hr); return false; }
        factory->MakeWindowAssociation(m_Window, DXGI_MWA_NO_ALT_ENTER | DXGI_MWA_NO_WINDOW_CHANGES);


        hr = m_SwapChain->GetBuffer(0, IID_PPV_ARGS(&m_BackBuffer));
        if (FAILED(hr)) { error = L"GetBuffer: " + HrToString(hr); return false; }
        hr = m_Device->CreateRenderTargetView(m_BackBuffer.Get(), nullptr, &m_Rtv);
        if (FAILED(hr)) { error = L"CreateRenderTargetView: " + HrToString(hr); return false; }
        return true;
    }

    bool Renderer::CreateCursorPipeline(std::wstring& error)
    {
        ComPtr<ID3DBlob> vsBlob, psBlob, errors;
        HRESULT hr = D3DCompile(kShaderSource, strlen(kShaderSource), "cursor", nullptr, nullptr, "vs", "vs_4_0", 0, 0, &vsBlob, &errors);
        if (FAILED(hr)) { error = L"vertex shader compile failed"; return false; }
        hr = D3DCompile(kShaderSource, strlen(kShaderSource), "cursor", nullptr, nullptr, "ps", "ps_4_0", 0, 0, &psBlob, &errors);
        if (FAILED(hr)) { error = L"pixel shader compile failed"; return false; }
        m_Device->CreateVertexShader(vsBlob->GetBufferPointer(), vsBlob->GetBufferSize(), nullptr, &m_Vs);
        m_Device->CreatePixelShader(psBlob->GetBufferPointer(), psBlob->GetBufferSize(), nullptr, &m_Ps);

        D3D11_SAMPLER_DESC sd = {};
        sd.Filter = D3D11_FILTER_MIN_MAG_MIP_POINT;
        sd.AddressU = sd.AddressV = sd.AddressW = D3D11_TEXTURE_ADDRESS_CLAMP;
        sd.MaxLOD = D3D11_FLOAT32_MAX;
        m_Device->CreateSamplerState(&sd, &m_Sampler);

        D3D11_BLEND_DESC bd = {};
        bd.RenderTarget[0].BlendEnable = TRUE;
        bd.RenderTarget[0].SrcBlend = D3D11_BLEND_SRC_ALPHA;
        bd.RenderTarget[0].DestBlend = D3D11_BLEND_INV_SRC_ALPHA;
        bd.RenderTarget[0].BlendOp = D3D11_BLEND_OP_ADD;
        bd.RenderTarget[0].SrcBlendAlpha = D3D11_BLEND_ONE;
        bd.RenderTarget[0].DestBlendAlpha = D3D11_BLEND_ZERO;
        bd.RenderTarget[0].BlendOpAlpha = D3D11_BLEND_OP_ADD;
        bd.RenderTarget[0].RenderTargetWriteMask = D3D11_COLOR_WRITE_ENABLE_ALL;
        m_Device->CreateBlendState(&bd, &m_Blend);

        D3D11_BUFFER_DESC cb = {};
        cb.ByteWidth = 16;
        cb.Usage = D3D11_USAGE_DYNAMIC;
        cb.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
        cb.CPUAccessFlags = D3D11_CPU_ACCESS_WRITE;
        m_Device->CreateBuffer(&cb, nullptr, &m_Constants);
        return m_Vs && m_Ps && m_Sampler && m_Blend && m_Constants;
    }

    // ------------------------------------------------------ colour correction
    // The colour settings of the graphics driver do not reach the virtual monitors,
    // so the compositor corrects the finished picture itself.
    void Renderer::SetPicture(const Picture& picture)
    {
        if (picture == m_Picture) return;
        m_Picture = picture;
        m_ForcePresent = true;
        SS_INFO(L"Picture: brightness %d, contrast %d, gamma %.2f, vibrance %d", picture.Brightness, picture.Contrast,
                picture.Gamma / 100.0, picture.Vibrance);
    }

    bool Renderer::PrepareScene()
    {
        if (m_Picture.Neutral())
        {
            m_SceneSrv.Reset(); m_SceneRtv.Reset(); m_Scene.Reset();
            return false;
        }
        if (m_SceneSrv && m_ColourPs && m_ColourConstants) return true;

        ComPtr<ID3DBlob> code, errors;
        if (FAILED(D3DCompile(kShaderSource, strlen(kShaderSource), "colour", nullptr, nullptr, "colour", "ps_4_0", 0, 0, &code, &errors)) ||
            FAILED(m_Device->CreatePixelShader(code->GetBufferPointer(), code->GetBufferSize(), nullptr, &m_ColourPs)))
        {
            SS_ERROR(L"Colour shader: %S", errors ? static_cast<const char*>(errors->GetBufferPointer()) : "not created");
            m_Picture = Picture{};
            return false;
        }

        D3D11_BUFFER_DESC cb = {};
        cb.ByteWidth = 16;
        cb.Usage = D3D11_USAGE_DEFAULT;
        cb.BindFlags = D3D11_BIND_CONSTANT_BUFFER;
        D3D11_TEXTURE2D_DESC td = {};
        td.Width = m_Width;
        td.Height = m_Height;
        td.MipLevels = td.ArraySize = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        td.SampleDesc.Count = 1;
        td.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET;
        HRESULT hr = m_Device->CreateBuffer(&cb, nullptr, &m_ColourConstants);
        if (SUCCEEDED(hr)) hr = m_Device->CreateTexture2D(&td, nullptr, &m_Scene);
        if (SUCCEEDED(hr)) hr = m_Device->CreateRenderTargetView(m_Scene.Get(), nullptr, &m_SceneRtv);
        if (SUCCEEDED(hr)) hr = m_Device->CreateShaderResourceView(m_Scene.Get(), nullptr, &m_SceneSrv);
        if (FAILED(hr))
        {
            SS_ERROR(L"Colour correction not possible: %s", HrToString(hr).c_str());
            m_Picture = Picture{};
            m_SceneSrv.Reset(); m_SceneRtv.Reset(); m_Scene.Reset();
            return false;
        }
        return true;
    }

    void Renderer::DrawScene()
    {
        const float values[4] = { (m_Picture.Brightness - 50) / 100.0f, m_Picture.Contrast / 50.0f,
                                  m_Picture.Gamma / 100.0f, m_Picture.Vibrance / 50.0f };
        m_Context->UpdateSubresource(m_ColourConstants.Get(), 0, nullptr, values, 0, 0);
        const float full[4] = { -1, 1, 1, -1 };
        D3D11_MAPPED_SUBRESOURCE mapped{};
        if (FAILED(m_Context->Map(m_Constants.Get(), 0, D3D11_MAP_WRITE_DISCARD, 0, &mapped))) return;
        memcpy(mapped.pData, full, sizeof(full));
        m_Context->Unmap(m_Constants.Get(), 0);

        D3D11_VIEWPORT vp = { 0, 0, (float)m_Width, (float)m_Height, 0, 1 };
        m_Context->RSSetViewports(1, &vp);
        m_Context->OMSetRenderTargets(1, m_Rtv.GetAddressOf(), nullptr);
        m_Context->OMSetBlendState(nullptr, nullptr, 0xFFFFFFFF);
        m_Context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
        m_Context->IASetInputLayout(nullptr);
        m_Context->VSSetShader(m_Vs.Get(), nullptr, 0);
        m_Context->VSSetConstantBuffers(0, 1, m_Constants.GetAddressOf());
        m_Context->PSSetShader(m_ColourPs.Get(), nullptr, 0);
        m_Context->PSSetConstantBuffers(0, 1, m_ColourConstants.GetAddressOf());
        m_Context->PSSetShaderResources(0, 1, m_SceneSrv.GetAddressOf());
        m_Context->Draw(4, 0);
        ID3D11ShaderResourceView* none = nullptr; // it is the target of the next picture
        m_Context->PSSetShaderResources(0, 1, &none);
    }

    // ----------------------------------------------------------------- capture
    ComPtr<ID3D11Device> Renderer::GetCaptureDevice(IDXGIAdapter1* adapter, ComPtr<ID3D11DeviceContext>& ctx)
    {
        DXGI_ADAPTER_DESC1 ad{};
        adapter->GetDesc1(&ad);
        auto key = LuidKey(ad.AdapterLuid);
        auto it = m_CaptureDevices.find(key);
        if (it != m_CaptureDevices.end())
        {
            ctx = it->second.second;
            return it->second.first;
        }
        ComPtr<ID3D11Device> device;
        HRESULT hr = D3D11CreateDevice(adapter, D3D_DRIVER_TYPE_UNKNOWN, nullptr, D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                                       nullptr, 0, D3D11_SDK_VERSION, &device, nullptr, &ctx);
        if (FAILED(hr))
        {
            SS_ERROR(L"D3D11CreateDevice (capture, %s): %s", ad.Description, HrToString(hr).c_str());
            return nullptr;
        }
        SS_INFO(L"Capture device created on %s (LUID %08X:%08X)", ad.Description, ad.AdapterLuid.HighPart, ad.AdapterLuid.LowPart);
        m_CaptureDevices[key] = { device, ctx };
        return device;
    }

    bool Renderer::SetupSource(CaptureSource& src)
    {
        src.LastRecreateAttempt = GetTickCount64();
        if (src.Duplication) src.Duplication->ReleaseFrame();
        src.Duplication.Reset();
        src.SharedOnCapture.Reset(); src.MutexOnCapture.Reset();
        src.SharedOnRender.Reset(); src.MutexOnRender.Reset();
        src.Staging.Reset(); src.RenderTexture.Reset();
        src.HasFrame = false;

        // Find the DXGI output of the virtual monitor.
        ComPtr<IDXGIAdapter1> adapter, ownerAdapter;
        ComPtr<IDXGIOutput> output, ownerOutput;
        for (UINT i = 0; !ownerOutput && m_Factory->EnumAdapters1(i, &adapter) != DXGI_ERROR_NOT_FOUND; ++i)
        {
            for (UINT j = 0; adapter->EnumOutputs(j, &output) != DXGI_ERROR_NOT_FOUND; ++j)
            {
                DXGI_OUTPUT_DESC desc{};
                output->GetDesc(&desc);
                if (_wcsicmp(desc.DeviceName, src.Monitor.GdiName.c_str()) == 0)
                {
                    ownerAdapter = adapter;
                    ownerOutput = output;
                    src.OutputDesc = desc;
                    break;
                }
                output.Reset();
            }
            adapter.Reset();
        }
        if (!ownerOutput)
        {
            // The factory caches the adapter list; a fresh factory sees new outputs.
            CreateDXGIFactory2(0, IID_PPV_ARGS(m_Factory.ReleaseAndGetAddressOf()));
            SS_WARN(L"Output %s not found (yet)", src.Monitor.GdiName.c_str());
            src.NeedsRecreate = true;
            return false;
        }

        DXGI_ADAPTER_DESC1 ad{};
        ownerAdapter->GetDesc1(&ad);
        DXGI_ADAPTER_DESC1 rd{};
        m_RenderAdapter->GetDesc1(&rd);
        src.SameDevice = LuidEqual(ad.AdapterLuid, rd.AdapterLuid);
        if (src.SameDevice)
        {
            src.CaptureDevice = m_Device;
            src.CaptureContext = m_Context;
        }
        else
        {
            src.CaptureDevice = GetCaptureDevice(ownerAdapter.Get(), src.CaptureContext);
            if (!src.CaptureDevice) { src.NeedsRecreate = true; return false; }
        }

        ComPtr<IDXGIOutput1> output1;
        HRESULT hr = ownerOutput.As(&output1);
        if (SUCCEEDED(hr))
        {
            ComPtr<IDXGIOutput5> output5;
            const DXGI_FORMAT formats[] = { DXGI_FORMAT_B8G8R8A8_UNORM };
            if (SUCCEEDED(ownerOutput.As(&output5)))
                hr = output5->DuplicateOutput1(src.CaptureDevice.Get(), 0, ARRAYSIZE(formats), formats, &src.Duplication);
            else
                hr = output1->DuplicateOutput(src.CaptureDevice.Get(), &src.Duplication);
        }
        if (FAILED(hr))
        {
            SS_WARN(L"DuplicateOutput(%s) failed: %s", src.Monitor.GdiName.c_str(), HrToString(hr).c_str());
            src.NeedsRecreate = true;
            return false;
        }

        const UINT w = (UINT)(src.OutputDesc.DesktopCoordinates.right - src.OutputDesc.DesktopCoordinates.left);
        const UINT h = (UINT)(src.OutputDesc.DesktopCoordinates.bottom - src.OutputDesc.DesktopCoordinates.top);

        D3D11_TEXTURE2D_DESC td = {};
        td.Width = w;
        td.Height = h;
        td.MipLevels = 1;
        td.ArraySize = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        td.SampleDesc.Count = 1;
        td.Usage = D3D11_USAGE_DEFAULT;
        td.BindFlags = D3D11_BIND_SHADER_RESOURCE | D3D11_BIND_RENDER_TARGET;

        if (src.SameDevice)
        {
            hr = m_Device->CreateTexture2D(&td, nullptr, &src.RenderTexture);
        }
        else
        {
            // Fast path: GPU shared texture between the two adapters.
            td.MiscFlags = D3D11_RESOURCE_MISC_SHARED_KEYEDMUTEX | D3D11_RESOURCE_MISC_SHARED_NTHANDLE;
            hr = src.CaptureDevice->CreateTexture2D(&td, nullptr, &src.SharedOnCapture);
            HANDLE shared = nullptr;
            if (SUCCEEDED(hr))
            {
                ComPtr<IDXGIResource1> res;
                hr = src.SharedOnCapture.As(&res);
                if (SUCCEEDED(hr)) hr = res->CreateSharedHandle(nullptr, DXGI_SHARED_RESOURCE_READ | DXGI_SHARED_RESOURCE_WRITE, nullptr, &shared);
            }
            if (SUCCEEDED(hr) && m_Device1) hr = m_Device1->OpenSharedResource1(shared, IID_PPV_ARGS(&src.SharedOnRender));
            if (shared) CloseHandle(shared);
            if (SUCCEEDED(hr))
            {
                src.SharedOnCapture.As(&src.MutexOnCapture);
                src.SharedOnRender.As(&src.MutexOnRender);
                SS_INFO(L"%s: GPU shared texture path", src.Monitor.GdiName.c_str());
            }
            else
            {
                SS_WARN(L"%s: shared texture not possible (%s) - using CPU copy", src.Monitor.GdiName.c_str(), HrToString(hr).c_str());
                src.SharedOnCapture.Reset(); src.SharedOnRender.Reset();
                D3D11_TEXTURE2D_DESC sd = td;
                sd.MiscFlags = 0;
                sd.BindFlags = 0;
                sd.Usage = D3D11_USAGE_STAGING;
                sd.CPUAccessFlags = D3D11_CPU_ACCESS_READ;
                hr = src.CaptureDevice->CreateTexture2D(&sd, nullptr, &src.Staging);
                td.MiscFlags = 0;
                if (SUCCEEDED(hr)) hr = m_Device->CreateTexture2D(&td, nullptr, &src.RenderTexture);
            }
        }
        if (FAILED(hr))
        {
            SS_ERROR(L"%s: texture creation failed %s", src.Monitor.GdiName.c_str(), HrToString(hr).c_str());
            src.NeedsRecreate = true;
            return false;
        }

        src.NeedsRecreate = false;
        SS_INFO(L"Capturing %s (%ux%u) on %s -> physical (%d,%d)", src.Monitor.GdiName.c_str(), w, h, ad.Description,
                src.Monitor.Plan.X, src.Monitor.Plan.Y);
        return true;
    }

    void Renderer::CaptureSourceFrame(CaptureSource& src)
    {
        if (src.NeedsRecreate)
        {
            if (GetTickCount64() - src.LastRecreateAttempt < 1000) return;
            if (!SetupSource(src)) return;
        }

        DXGI_OUTDUPL_FRAME_INFO info{};
        ComPtr<IDXGIResource> resource;
        HRESULT hr = src.Duplication->AcquireNextFrame(0, &info, &resource);
        if (hr == DXGI_ERROR_WAIT_TIMEOUT) return;
        if (FAILED(hr))
        {
            if (hr != DXGI_ERROR_ACCESS_LOST) SS_WARN(L"%s: AcquireNextFrame %s", src.Monitor.GdiName.c_str(), HrToString(hr).c_str());
            src.NeedsRecreate = true;
            return;
        }

        // The mouse pointer is read live (UpdateCursorLive), not from the frames.

        if (info.LastPresentTime.QuadPart != 0 && resource)
        {
            ComPtr<ID3D11Texture2D> frame;
            if (SUCCEEDED(resource.As(&frame)))
            {
                // Only the changed parts of the desktop are copied. A static desktop
                // therefore costs (almost) nothing - this matters a lot for the CPU
                // copy path and for software rendered (WARP) virtual monitors.
                const auto& rects = CollectChangedRects(src, info);
                const bool full = rects.empty();

                auto copyRegions = [&](ID3D11DeviceContext* ctx, ID3D11Texture2D* dst)
                {
                    if (full)
                    {
                        ctx->CopyResource(dst, frame.Get());
                        return;
                    }
                    for (const RECT& r : rects)
                    {
                        D3D11_BOX box{ (UINT)r.left, (UINT)r.top, 0, (UINT)r.right, (UINT)r.bottom, 1 };
                        ctx->CopySubresourceRegion(dst, 0, box.left, box.top, 0, frame.Get(), 0, &box);
                    }
                };

                if (src.SameDevice)
                {
                    copyRegions(m_Context.Get(), src.RenderTexture.Get());
                    src.HasFrame = true;
                    src.Updated = true;
                }
                else if (src.SharedOnCapture)
                {
                    if (src.MutexOnCapture->AcquireSync(0, 50) == S_OK)
                    {
                        copyRegions(src.CaptureContext.Get(), src.SharedOnCapture.Get());
                        src.MutexOnCapture->ReleaseSync(0);
                        src.HasFrame = true;
                        src.Updated = true;
                    }
                }
                else if (src.Staging)
                {
                    copyRegions(src.CaptureContext.Get(), src.Staging.Get());
                    D3D11_MAPPED_SUBRESOURCE mapped{};
                    if (SUCCEEDED(src.CaptureContext->Map(src.Staging.Get(), 0, D3D11_MAP_READ, 0, &mapped)))
                    {
                        if (full)
                        {
                            m_Context->UpdateSubresource(src.RenderTexture.Get(), 0, nullptr, mapped.pData, mapped.RowPitch, 0);
                        }
                        else
                        {
                            const BYTE* base = static_cast<const BYTE*>(mapped.pData);
                            for (const RECT& r : rects)
                            {
                                D3D11_BOX box{ (UINT)r.left, (UINT)r.top, 0, (UINT)r.right, (UINT)r.bottom, 1 };
                                m_Context->UpdateSubresource(src.RenderTexture.Get(), 0, &box,
                                                             base + (size_t)r.top * mapped.RowPitch + (size_t)r.left * 4, mapped.RowPitch, 0);
                            }
                        }
                        src.CaptureContext->Unmap(src.Staging.Get(), 0);
                        src.HasFrame = true;
                        src.Updated = true;
                    }
                }
                ++m_FramesCaptured;
            }
        }
        src.Duplication->ReleaseFrame();
    }

    // Returns the changed rectangles of the current frame (dirty rects + move
    // destinations), clipped to the output. An empty result means "copy all".
    const std::vector<RECT>& Renderer::CollectChangedRects(CaptureSource& src, const DXGI_OUTDUPL_FRAME_INFO& info)
    {
        src.ChangedRects.clear();
        if (!src.HasFrame || info.TotalMetadataBufferSize == 0) return src.ChangedRects; // first frame: full copy

        const LONG w = src.OutputDesc.DesktopCoordinates.right - src.OutputDesc.DesktopCoordinates.left;
        const LONG h = src.OutputDesc.DesktopCoordinates.bottom - src.OutputDesc.DesktopCoordinates.top;
        if (src.MetaBuffer.size() < info.TotalMetadataBufferSize) src.MetaBuffer.resize(info.TotalMetadataBufferSize);

        auto add = [&](RECT r)
        {
            r.left = std::max(0L, r.left);
            r.top = std::max(0L, r.top);
            r.right = std::min(w, r.right);
            r.bottom = std::min(h, r.bottom);
            if (r.right > r.left && r.bottom > r.top) src.ChangedRects.push_back(r);
        };

        UINT size = 0;
        if (SUCCEEDED(src.Duplication->GetFrameMoveRects((UINT)src.MetaBuffer.size(),
                reinterpret_cast<DXGI_OUTDUPL_MOVE_RECT*>(src.MetaBuffer.data()), &size)))
        {
            auto* moves = reinterpret_cast<DXGI_OUTDUPL_MOVE_RECT*>(src.MetaBuffer.data());
            for (UINT i = 0; i < size / sizeof(DXGI_OUTDUPL_MOVE_RECT); ++i)
            {
                const auto& m = moves[i];
                LONG mw = m.DestinationRect.right - m.DestinationRect.left;
                LONG mh = m.DestinationRect.bottom - m.DestinationRect.top;
                add(RECT{ m.DestinationRect.left, m.DestinationRect.top, m.DestinationRect.left + mw, m.DestinationRect.top + mh });
            }
        }
        else
        {
            src.ChangedRects.clear();
            return src.ChangedRects;
        }

        size = 0;
        if (SUCCEEDED(src.Duplication->GetFrameDirtyRects((UINT)src.MetaBuffer.size(),
                reinterpret_cast<RECT*>(src.MetaBuffer.data()), &size)))
        {
            auto* dirty = reinterpret_cast<RECT*>(src.MetaBuffer.data());
            for (UINT i = 0; i < size / sizeof(RECT); ++i) add(dirty[i]);
        }
        else
        {
            src.ChangedRects.clear();
            return src.ChangedRects;
        }

        // Many small rectangles or more than ~70% of the area: one full copy is cheaper.
        LONGLONG area = 0;
        for (const RECT& r : src.ChangedRects) area += (LONGLONG)(r.right - r.left) * (r.bottom - r.top);
        if (src.ChangedRects.size() > 128 || area * 10 > (LONGLONG)w * h * 7) src.ChangedRects.clear();
        return src.ChangedRects;
    }

    // ------------------------------------------------------------ live cursor
    // Reads the real cursor position and shape right before presenting. This
    // keeps mouse movement at display latency instead of lagging behind the
    // capture pipeline. (The driver declares a hardware cursor, so Windows does
    // not draw the pointer into the virtual monitor frames.)
    void Renderer::UpdateCursorLive()
    {
        CURSORINFO ci = { sizeof(ci) };
        if (!GetCursorInfo(&ci) || !(ci.flags & CURSOR_SHOWING) || (ci.flags & CURSOR_SUPPRESSED) || !ci.hCursor)
        {
            m_Cursor.Visible = false;
            return;
        }
        if (ci.hCursor != m_Cursor.Handle)
        {
            m_Cursor.Handle = ci.hCursor;
            BuildCursorTexture(ci.hCursor);
        }
        m_Cursor.DesktopPos = POINT{ ci.ptScreenPos.x - m_Cursor.HotSpot.x, ci.ptScreenPos.y - m_Cursor.HotSpot.y };
        m_Cursor.Visible = m_Cursor.View != nullptr;
    }

    // Renders the cursor on a black and on a white background and derives
    // colour + alpha from the difference. Works for colour, alpha and
    // monochrome (incl. XOR) cursors without parsing their formats.
    void Renderer::BuildCursorTexture(HCURSOR cursor)
    {
        m_Cursor.Texture.Reset();
        m_Cursor.View.Reset();

        ICONINFO ii = {};
        if (!GetIconInfo(cursor, &ii)) return;
        BITMAP bm = {};
        LONG w = 0, h = 0;
        if (ii.hbmColor && GetObjectW(ii.hbmColor, sizeof(bm), &bm)) { w = bm.bmWidth; h = bm.bmHeight; }
        else if (ii.hbmMask && GetObjectW(ii.hbmMask, sizeof(bm), &bm)) { w = bm.bmWidth; h = bm.bmHeight / 2; }
        m_Cursor.HotSpot = POINT{ (LONG)ii.xHotspot, (LONG)ii.yHotspot };
        if (ii.hbmColor) DeleteObject(ii.hbmColor);
        if (ii.hbmMask) DeleteObject(ii.hbmMask);
        if (w <= 0 || h <= 0 || w > 512 || h > 512) return;

        BITMAPINFO bi = {};
        bi.bmiHeader.biSize = sizeof(bi.bmiHeader);
        bi.bmiHeader.biWidth = w;
        bi.bmiHeader.biHeight = -h; // top-down
        bi.bmiHeader.biPlanes = 1;
        bi.bmiHeader.biBitCount = 32;
        bi.bmiHeader.biCompression = BI_RGB;

        HDC screen = GetDC(nullptr);
        HDC dc = CreateCompatibleDC(screen);
        void* bitsBlack = nullptr;
        void* bitsWhite = nullptr;
        HBITMAP black = CreateDIBSection(screen, &bi, DIB_RGB_COLORS, &bitsBlack, nullptr, 0);
        HBITMAP white = CreateDIBSection(screen, &bi, DIB_RGB_COLORS, &bitsWhite, nullptr, 0);
        ReleaseDC(nullptr, screen);
        if (!dc || !black || !white)
        {
            if (black) DeleteObject(black);
            if (white) DeleteObject(white);
            if (dc) DeleteDC(dc);
            return;
        }

        const size_t count = (size_t)w * h;
        memset(bitsBlack, 0x00, count * 4);
        memset(bitsWhite, 0xFF, count * 4);
        HGDIOBJ old = SelectObject(dc, black);
        DrawIconEx(dc, 0, 0, cursor, w, h, 0, nullptr, DI_NORMAL);
        SelectObject(dc, white);
        DrawIconEx(dc, 0, 0, cursor, w, h, 0, nullptr, DI_NORMAL);
        SelectObject(dc, old);
        GdiFlush();

        std::vector<UINT32> pixels(count);
        const UINT32* pb = static_cast<const UINT32*>(bitsBlack);
        const UINT32* pw = static_cast<const UINT32*>(bitsWhite);
        for (size_t i = 0; i < count; ++i)
        {
            int bR = (pb[i] >> 16) & 0xFF, bG = (pb[i] >> 8) & 0xFF, bB = pb[i] & 0xFF;
            int wR = (pw[i] >> 16) & 0xFF, wG = (pw[i] >> 8) & 0xFF, wB = pw[i] & 0xFF;
            // alpha = 255 - (white - black); XOR pixels (white on black, black on white) become opaque.
            int diff = ((wR - bR) + (wG - bG) + (wB - bB)) / 3;
            int a = std::clamp(255 - diff, 0, 255);
            if (a == 0) { pixels[i] = 0; continue; }
            int r = std::min(255, bR * 255 / a), g = std::min(255, bG * 255 / a), b = std::min(255, bB * 255 / a);
            if (diff < 0) { r = g = b = 255 - ((wR + wG + wB) / 3); } // inverted pixel: draw contrasting colour
            pixels[i] = ((UINT32)a << 24) | ((UINT32)r << 16) | ((UINT32)g << 8) | (UINT32)b;
        }
        DeleteObject(black);
        DeleteObject(white);
        DeleteDC(dc);

        D3D11_TEXTURE2D_DESC td = {};
        td.Width = (UINT)w;
        td.Height = (UINT)h;
        td.MipLevels = 1;
        td.ArraySize = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        td.SampleDesc.Count = 1;
        td.Usage = D3D11_USAGE_DEFAULT;
        td.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA init = { pixels.data(), (UINT)w * 4, 0 };
        if (SUCCEEDED(m_Device->CreateTexture2D(&td, &init, &m_Cursor.Texture)))
        {
            m_Device->CreateShaderResourceView(m_Cursor.Texture.Get(), nullptr, &m_Cursor.View);
            m_Cursor.Width = (UINT)w;
            m_Cursor.Height = (UINT)h;
            m_CursorShapeChanged = true;
        }
    }

    void Renderer::LogStats()
    {
        ULONGLONG now = GetTickCount64();
        if (m_StatsStart == 0) { m_StatsStart = now; return; }
        if (now - m_StatsStart < 60000) return;
        double secs = (now - m_StatsStart) / 1000.0;
        UINT withFrame = 0;
        for (const auto& s : m_Sources) if (s->HasFrame) ++withFrame;
        SS_INFO(L"Stats: %.1f fps presented, %.1f captured frames/s, %u/%zu monitors have content, cursor %s, longest present %llu ms",
                m_FramesPresented / secs, m_FramesCaptured / secs, withFrame, m_Sources.size(), m_Cursor.Visible ? L"visible" : L"hidden",
                m_LongestWait);
        m_LongestWait = 0;
        m_StatsStart = now;
        m_FramesPresented = 0;
        m_FramesCaptured = 0;
    }

    // ------------------------------------------------------------------ cursor
    void Renderer::UpdateCursorFromFrame(CaptureSource& src, const DXGI_OUTDUPL_FRAME_INFO& info)
    {
        if (info.LastMouseUpdateTime.QuadPart != 0)
        {
            POINT desktopPos{ src.OutputDesc.DesktopCoordinates.left + info.PointerPosition.Position.x,
                              src.OutputDesc.DesktopCoordinates.top + info.PointerPosition.Position.y };
            if (info.PointerPosition.Visible)
            {
                m_Cursor.Visible = true;
                m_Cursor.DesktopPos = desktopPos;
                m_Cursor.LastUpdate = info.LastMouseUpdateTime;
            }
            else if (info.LastMouseUpdateTime.QuadPart >= m_Cursor.LastUpdate.QuadPart)
            {
                // Hidden on this output; only hide if the cursor was last seen here.
                const RECT& r = src.Monitor.DesktopRect;
                if (m_Cursor.DesktopPos.x >= r.left && m_Cursor.DesktopPos.x < r.right &&
                    m_Cursor.DesktopPos.y >= r.top && m_Cursor.DesktopPos.y < r.bottom)
                {
                    m_Cursor.Visible = false;
                }
            }
        }

        if (info.PointerShapeBufferSize > 0)
        {
            m_Cursor.ShapeBuffer.resize(info.PointerShapeBufferSize);
            UINT required = 0;
            if (SUCCEEDED(src.Duplication->GetFramePointerShape(info.PointerShapeBufferSize, m_Cursor.ShapeBuffer.data(),
                                                                &required, &m_Cursor.ShapeInfo)))
            {
                m_Cursor.ShapeDirty = true;
            }
        }
    }

    void Renderer::UploadCursorShape()
    {
        m_Cursor.ShapeDirty = false;
        const auto& si = m_Cursor.ShapeInfo;
        const BYTE* buf = m_Cursor.ShapeBuffer.data();
        UINT w = si.Width;
        UINT h = si.Type == DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME ? si.Height / 2 : si.Height;
        if (w == 0 || h == 0 || w > 256 || h > 256) return;

        // Convert every shape type into straight-alpha BGRA. XOR (invert) pixels
        // cannot be expressed with alpha blending and are drawn black with a
        // white outline effect approximated as opaque black.
        std::vector<UINT32> pixels(w * h, 0);
        for (UINT y = 0; y < h; ++y)
        {
            for (UINT x = 0; x < w; ++x)
            {
                UINT32 out = 0;
                switch (si.Type)
                {
                case DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MONOCHROME:
                {
                    BYTE mask = (BYTE)(0x80 >> (x % 8));
                    bool andBit = (buf[y * si.Pitch + x / 8] & mask) != 0;
                    bool xorBit = (buf[(y + h) * si.Pitch + x / 8] & mask) != 0;
                    if (!andBit) out = xorBit ? 0xFFFFFFFF : 0xFF000000;
                    else if (xorBit) out = 0xFF000000; // invert -> black
                    break;
                }
                case DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR:
                    out = reinterpret_cast<const UINT32*>(buf + y * si.Pitch)[x];
                    break;
                case DXGI_OUTDUPL_POINTER_SHAPE_TYPE_MASKED_COLOR:
                {
                    UINT32 p = reinterpret_cast<const UINT32*>(buf + y * si.Pitch)[x];
                    if ((p & 0xFF000000) == 0) out = p | 0xFF000000;          // opaque color
                    else out = (p & 0x00FFFFFF) ? 0xFF000000 : 0;            // XOR pixel
                    break;
                }
                default:
                    break;
                }
                pixels[y * w + x] = out;
            }
        }

        D3D11_TEXTURE2D_DESC td = {};
        td.Width = w;
        td.Height = h;
        td.MipLevels = 1;
        td.ArraySize = 1;
        td.Format = DXGI_FORMAT_B8G8R8A8_UNORM;
        td.SampleDesc.Count = 1;
        td.Usage = D3D11_USAGE_DEFAULT;
        td.BindFlags = D3D11_BIND_SHADER_RESOURCE;
        D3D11_SUBRESOURCE_DATA init = { pixels.data(), w * 4, 0 };
        m_Cursor.Texture.Reset();
        m_Cursor.View.Reset();
        if (SUCCEEDED(m_Device->CreateTexture2D(&td, &init, &m_Cursor.Texture)))
        {
            m_Device->CreateShaderResourceView(m_Cursor.Texture.Get(), nullptr, &m_Cursor.View);
            m_Cursor.Width = w;
            m_Cursor.Height = h;
        }
    }

    void Renderer::DrawCursor(ID3D11RenderTargetView* target)
    {
        if (!m_Cursor.Visible || !m_Cursor.View) return;

        // Map desktop position -> physical screen position via the monitor that contains it.
        const CaptureSource* owner = nullptr;
        for (const auto& s : m_Sources)
        {
            const RECT& r = s->Monitor.DesktopRect;
            POINT hot{ m_Cursor.DesktopPos.x + m_Cursor.HotSpot.x, m_Cursor.DesktopPos.y + m_Cursor.HotSpot.y };
            if (hot.x >= r.left && hot.x < r.right && hot.y >= r.top && hot.y < r.bottom) { owner = s.get(); break; }
        }
        if (!owner) return;

        float x = (float)(owner->Monitor.Plan.X + (m_Cursor.DesktopPos.x - owner->Monitor.DesktopRect.left));
        float y = (float)(owner->Monitor.Plan.Y + (m_Cursor.DesktopPos.y - owner->Monitor.DesktopRect.top));
        float rect[4] = {
            x / m_Width * 2.0f - 1.0f,
            1.0f - y / m_Height * 2.0f,
            (x + m_Cursor.Width) / m_Width * 2.0f - 1.0f,
            1.0f - (y + m_Cursor.Height) / m_Height * 2.0f,
        };
        D3D11_MAPPED_SUBRESOURCE mapped{};
        if (FAILED(m_Context->Map(m_Constants.Get(), 0, D3D11_MAP_WRITE_DISCARD, 0, &mapped))) return;
        memcpy(mapped.pData, rect, sizeof(rect));
        m_Context->Unmap(m_Constants.Get(), 0);

        D3D11_VIEWPORT vp = { 0, 0, (float)m_Width, (float)m_Height, 0, 1 };
        m_Context->RSSetViewports(1, &vp);
        m_Context->OMSetRenderTargets(1, &target, nullptr);
        m_Context->OMSetBlendState(m_Blend.Get(), nullptr, 0xFFFFFFFF);
        m_Context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLESTRIP);
        m_Context->IASetInputLayout(nullptr);
        m_Context->VSSetShader(m_Vs.Get(), nullptr, 0);
        m_Context->VSSetConstantBuffers(0, 1, m_Constants.GetAddressOf());
        m_Context->PSSetShader(m_Ps.Get(), nullptr, 0);
        m_Context->PSSetShaderResources(0, 1, m_Cursor.View.GetAddressOf());
        m_Context->PSSetSamplers(0, 1, m_Sampler.GetAddressOf());
        m_Context->Draw(4, 0);
    }

    // ------------------------------------------------------------------- frame
    bool Renderer::RenderFrame(bool* presented)
    {
        if (presented) *presented = false;
        if (!m_SwapChain) return false;

        // A picture that is waiting is replaced by the newer one, so more than two per refresh
        // only cost GPU time.
        if (QpcUs() - m_LastPresentUs < m_MinInterval) return true;

        for (auto& s : m_Sources) CaptureSourceFrame(*s);
        UpdateCursorLive();

        // Only present when something changed: new desktop content or a cursor
        // change. An idle desktop then costs (almost) no CPU/GPU at all.
        bool changed = m_ForcePresent || m_CursorShapeChanged;
        m_CursorShapeChanged = false;
        for (auto& s : m_Sources) changed |= s->Updated;
        if (m_Cursor.Visible != m_LastCursorVisible ||
            (m_Cursor.Visible && (m_Cursor.DesktopPos.x != m_LastCursorPos.x || m_Cursor.DesktopPos.y != m_LastCursorPos.y)))
            changed = true;
        if (!changed)
        {
            LogStats();
            return true;
        }
        m_ForcePresent = false;
        m_LastCursorVisible = m_Cursor.Visible;
        m_LastCursorPos = m_Cursor.DesktopPos;
        for (auto& s : m_Sources) s->Updated = false;

        // FLIP_DISCARD: the back buffer content is undefined, redraw everything.
        const bool corrected = PrepareScene();
        ID3D11Texture2D* target = corrected ? m_Scene.Get() : m_BackBuffer.Get();
        ID3D11RenderTargetView* targetView = corrected ? m_SceneRtv.Get() : m_Rtv.Get();
        const float black[4] = { 0, 0, 0, 1 };
        m_Context->ClearRenderTargetView(targetView, black);

        for (auto& s : m_Sources)
        {
            if (!s->HasFrame) continue;
            const auto& p = s->Monitor.Plan;
            if (p.X < 0 || p.Y < 0 || (UINT)p.X >= m_Width || (UINT)p.Y >= m_Height) continue;

            D3D11_BOX box = {};
            box.right = std::min<UINT>((UINT)p.Width, m_Width - (UINT)p.X);
            box.bottom = std::min<UINT>((UINT)p.Height, m_Height - (UINT)p.Y);
            box.back = 1;

            if (s->SharedOnRender)
            {
                D3D11_TEXTURE2D_DESC d{};
                s->SharedOnRender->GetDesc(&d);
                box.right = std::min(box.right, d.Width);
                box.bottom = std::min(box.bottom, d.Height);
                if (s->MutexOnRender->AcquireSync(0, 16) == S_OK)
                {
                    m_Context->CopySubresourceRegion(target, 0, (UINT)p.X, (UINT)p.Y, 0, s->SharedOnRender.Get(), 0, &box);
                    s->MutexOnRender->ReleaseSync(0);
                }
            }
            else if (s->RenderTexture)
            {
                D3D11_TEXTURE2D_DESC d{};
                s->RenderTexture->GetDesc(&d);
                box.right = std::min(box.right, d.Width);
                box.bottom = std::min(box.bottom, d.Height);
                m_Context->CopySubresourceRegion(target, 0, (UINT)p.X, (UINT)p.Y, 0, s->RenderTexture.Get(), 0, &box);
            }
        }

        DrawCursor(targetView);
        if (corrected) DrawScene();

        const ULONGLONG presentStart = QpcUs();
        HRESULT hr = m_SwapChain->Present(0, 0);
        const ULONGLONG presentEnd = QpcUs();
        m_LongestWait = std::max(m_LongestWait, (presentEnd - presentStart) / 1000);
        m_LastPresentUs = presentEnd;
        if (hr == DXGI_ERROR_DEVICE_REMOVED || hr == DXGI_ERROR_DEVICE_RESET)
        {
            SS_ERROR(L"Device lost: %s", HrToString(m_Device->GetDeviceRemovedReason()).c_str());
            m_DeviceLost = true;
            return false;
        }
        ++m_FramesPresented;
        if (presented) *presented = true;
        LogStats();
        return true;
    }
}
