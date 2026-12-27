// ============================================================================
//  ScreenSplitter compositor - capture (DXGI Desktop Duplication) + presentation
//  Copyright (c) 2026 ScreenSplitter contributors. MIT License.
// ============================================================================
#pragma once
#include "Common.h"
#include "Topology.h"
#include <d3d11_1.h>
#include <dxgi1_6.h>
#include <map>
#include <memory>

namespace ss
{
    // One captured virtual monitor.
    struct CaptureSource
    {
        ActiveMonitor Monitor;
        ComPtr<ID3D11Device> CaptureDevice;          // device on the adapter that owns the output
        ComPtr<ID3D11DeviceContext> CaptureContext;
        ComPtr<IDXGIOutputDuplication> Duplication;

        // Transfer to the render device: shared texture (fast path) or staging (fallback).
        ComPtr<ID3D11Texture2D> SharedOnCapture;
        ComPtr<IDXGIKeyedMutex> MutexOnCapture;
        ComPtr<ID3D11Texture2D> SharedOnRender;
        ComPtr<IDXGIKeyedMutex> MutexOnRender;
        ComPtr<ID3D11Texture2D> Staging;              // fallback path (CPU copy)
        ComPtr<ID3D11Texture2D> RenderTexture;        // fallback target on render device
        bool SameDevice = false;                      // capture device == render device
        bool HasFrame = false;
        bool Updated = false;                         // new content since the last present
        std::vector<BYTE> MetaBuffer;                 // dirty/move rect buffer
        std::vector<RECT> ChangedRects;
        bool NeedsRecreate = true;
        ULONGLONG LastRecreateAttempt = 0;
        DXGI_OUTPUT_DESC OutputDesc{};
    };

    struct CursorState
    {
        bool Visible = false;
        POINT DesktopPos{};                // hot spot position in desktop coordinates (top-left of shape)
        LARGE_INTEGER LastUpdate{};
        ComPtr<ID3D11Texture2D> Texture;
        ComPtr<ID3D11ShaderResourceView> View;
        UINT Width = 0, Height = 0;
        std::vector<BYTE> ShapeBuffer;
        DXGI_OUTDUPL_POINTER_SHAPE_INFO ShapeInfo{};
        bool ShapeDirty = false;
        HCURSOR Handle = nullptr;          // live cursor handle the texture was built from
        POINT HotSpot{};
    };

    class Renderer
    {
    public:
        Renderer() = default;
        ~Renderer() { Shutdown(); }

        // Creates window, devices and duplications on the calling thread's desktop.
        bool Initialize(const ActiveLayout& layout, HWND window, std::wstring& error);
        void Shutdown();

        // Brightness, contrast, gamma and vibrance of everything on the screen.
        void SetPicture(const Picture& picture);

        // Captures new frames and presents. Returns false on a fatal error
        // (caller recreates everything).
        bool RenderFrame(bool* presented = nullptr);

        const ActiveLayout& Layout() const { return m_Layout; }
        bool DeviceLost() const { return m_DeviceLost; }

    private:
        bool CreateRenderDevice(std::wstring& error);
        bool CreateSwapChain(std::wstring& error);
        bool CreateCursorPipeline(std::wstring& error);
        bool SetupSource(CaptureSource& src);
        void CaptureSourceFrame(CaptureSource& src);
        const std::vector<RECT>& CollectChangedRects(CaptureSource& src, const DXGI_OUTDUPL_FRAME_INFO& info);
        void UpdateCursorFromFrame(CaptureSource& src, const DXGI_OUTDUPL_FRAME_INFO& info);
        void UploadCursorShape();
        bool PrepareScene();
        void DrawScene();
        void DrawCursor(ID3D11RenderTargetView* target);
        void UpdateCursorLive();
        void BuildCursorTexture(HCURSOR cursor);
        ComPtr<ID3D11Device> GetCaptureDevice(IDXGIAdapter1* adapter, ComPtr<ID3D11DeviceContext>& ctx);

        ActiveLayout m_Layout;
        HWND m_Window = nullptr;
        UINT m_Width = 0, m_Height = 0;
        bool m_DeviceLost = false;

        ComPtr<IDXGIFactory2> m_Factory;
        ComPtr<IDXGIAdapter1> m_RenderAdapter;
        ComPtr<ID3D11Device> m_Device;
        ComPtr<ID3D11Device1> m_Device1;
        ComPtr<ID3D11DeviceContext> m_Context;
        ComPtr<IDXGISwapChain1> m_SwapChain;
        ComPtr<ID3D11RenderTargetView> m_Rtv;
        ComPtr<ID3D11Texture2D> m_BackBuffer;

        // cursor pipeline
        ComPtr<ID3D11VertexShader> m_Vs;
        ComPtr<ID3D11PixelShader> m_Ps;
        ComPtr<ID3D11SamplerState> m_Sampler;
        ComPtr<ID3D11BlendState> m_Blend;
        ComPtr<ID3D11Buffer> m_Constants;

        // colour correction: the picture is composed in m_Scene and drawn through a shader.
        // Without a correction all of this is unused and costs nothing.
        Picture m_Picture;
        ComPtr<ID3D11PixelShader> m_ColourPs;
        ComPtr<ID3D11Buffer> m_ColourConstants;
        ComPtr<ID3D11Texture2D> m_Scene;
        ComPtr<ID3D11RenderTargetView> m_SceneRtv;
        ComPtr<ID3D11ShaderResourceView> m_SceneSrv;

        std::map<LONGLONG, std::pair<ComPtr<ID3D11Device>, ComPtr<ID3D11DeviceContext>>> m_CaptureDevices;
        std::vector<std::unique_ptr<CaptureSource>> m_Sources;
        CursorState m_Cursor;
        bool m_ForcePresent = true;
        bool m_CursorShapeChanged = false;
        ULONGLONG m_LastPresentUs = 0;
        static constexpr ULONGLONG m_MinInterval = 7000; // microseconds between two pictures
        bool m_LastCursorVisible = false;
        POINT m_LastCursorPos{};

        // statistics (logged every 60 s)
        ULONGLONG m_StatsStart = 0;
        UINT m_FramesPresented = 0;
        UINT m_FramesCaptured = 0;
        ULONGLONG m_LongestWait = 0;       // ms
        void LogStats();
    };
}
