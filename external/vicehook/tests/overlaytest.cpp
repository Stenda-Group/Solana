// Renders a sample draw list through the overlay's own paint code into a PNG,
// without the game: rects, text, an image (both sizes), and notifications.
// Then checks that a notification's time starts when it can first be seen, and that early ones wait their turn.
//   overlaytest.exe <image file> <out.png>
#include "../src/overlay.cpp"

#include <cstdarg>

void vhLog(const char* fmt, ...) {
    va_list ap;
    va_start(ap, fmt);
    vprintf(fmt, ap);
    va_end(ap);
    printf("\n");
}

const std::wstring& vhDir() {
    static std::wstring d = L".";
    return d;
}

bool g_front = true;  // stands in for the game window being in front (this test has no game window)

int wmain(int argc, wchar_t** argv) {
    if (argc < 3) { fprintf(stderr, "usage: overlaytest <image> <out.png>\n"); return 2; }
    g_toastsSeen = [] { return g_front; };
    const int w = 1280, h = 720;
    CoInitializeEx(nullptr, COINIT_MULTITHREADED);
    ID2D1Factory* d2d = nullptr;
    IDWriteFactory* dw = nullptr;
    IWICImagingFactory* wic = nullptr;
    IWICBitmap* target = nullptr;
    ID2D1RenderTarget* rt = nullptr;
    if (FAILED(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, &d2d)) ||
        FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory), reinterpret_cast<IUnknown**>(&dw))) ||
        FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic))) ||
        FAILED(wic->CreateBitmap(w, h, GUID_WICPixelFormat32bppPBGRA, WICBitmapCacheOnLoad, &target)) ||
        FAILED(d2d->CreateWicBitmapRenderTarget(
            target, D2D1::RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_DEFAULT,
                                                 D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED)),
            &rt))) {
        fprintf(stderr, "no Direct2D/WIC\n");
        return 2;
    }

    char path[MAX_PATH * 3];
    WideCharToMultiByte(CP_UTF8, 0, argv[1], -1, path, sizeof(path), nullptr, nullptr);
    overlayBeginFrame();
    drawRect(0, 0, 1, 1, 0x30405080);  // stands in for the game
    int tex = createTexture(path);
    drawImage(tex, 0.55f, 0.05f, 0.40f, 0, 1.f);         // aspect kept
    drawImage(tex, 0.55f, 0.55f, 0.20f, 0.15f, 0.5f);    // stretched, half opacity
    drawImage(createTexture("no-such-file.png"), 0, 0, 1, 1, 1.f);  // -1: draws nothing
    drawText("drawText left", 0.03f, 0.05f, 0.04f, 0xFFFFFFFF, 0);
    drawText("centre", 0.25f, 0.12f, 0.04f, 0x2EE6D6FF, 1);
    showNotification("First notification");
    showNotification("Plugins reloaded: 1 unloaded, 1 loaded");
    showNotification("Native count done: see ViceTrace.log");
    overlayToasts();

    rt->BeginDraw();
    paint(rt, dw, wic, g_building, w, h);
    HRESULT hr = rt->EndDraw();

    IWICStream* stream = nullptr;
    IWICBitmapEncoder* enc = nullptr;
    IWICBitmapFrameEncode* frame = nullptr;
    bool ok = SUCCEEDED(hr) && tex == 0 && SUCCEEDED(wic->CreateStream(&stream)) &&
              SUCCEEDED(stream->InitializeFromFilename(argv[2], GENERIC_WRITE)) &&
              SUCCEEDED(wic->CreateEncoder(GUID_ContainerFormatPng, nullptr, &enc)) &&
              SUCCEEDED(enc->Initialize(stream, WICBitmapEncoderNoCache)) &&
              SUCCEEDED(enc->CreateNewFrame(&frame, nullptr)) && SUCCEEDED(frame->Initialize(nullptr)) &&
              SUCCEEDED(frame->WriteSource(target, nullptr)) && SUCCEEDED(frame->Commit()) && SUCCEEDED(enc->Commit());
    const size_t items = g_building.size();

    // Plugins load, and may toast, about 45 s before the game's first frame: a toast sent long before it is first
    // drawn still shows, while the sample's, drawn above, have run out by then.
    showNotification("Sent before the first frame");
    Sleep(static_cast<DWORD>(kToastMs) + 100);
    overlayBeginFrame();
    overlayToasts();
    const bool late = g_building.size() == 3;  // one toast: its box, its bar and its text
    printf("%s a toast sent %llu ms before it is first drawn still shows\n", late ? "pass" : "FAIL", kToastMs + 100);
    ok = ok && late;

    // Seven toasts sent before the first frame: none is dropped unseen. The 5 oldest show, then the other 2 once those
    // have run out (their times are set to have run out, not waited for).
    for (auto& t : g_toasts) t.until = 1;  // the toast above
    for (int i = 1; i <= 7; i++) showNotification(("Early toast " + std::to_string(i)).c_str());
    overlayBeginFrame();
    overlayToasts();
    const bool round1 = g_building.size() == 15 && g_building[2].str == L"Early toast 5" &&
                        g_building[14].str == L"Early toast 1";  // the 5 oldest, newest at the bottom
    for (auto& t : g_toasts)
        if (t.until) t.until = 1;
    overlayBeginFrame();
    overlayToasts();
    const bool queued = round1 && g_building.size() == 6 && g_building[2].str == L"Early toast 7" &&
                        g_building[5].str == L"Early toast 6";
    printf("%s seven toasts sent before the first frame all show, 5 and then 2\n", queued ? "pass" : "FAIL");
    ok = ok && queued;

    // While the player is in another window the overlay is hidden: a toast drawn then keeps its time until the game is
    // in front again, and only then starts it.
    for (auto& t : g_toasts) t.until = 1;  // the toasts above
    g_front = false;
    showNotification("Sent while the game is behind another window");
    overlayBeginFrame();
    overlayToasts();
    overlayBeginFrame();
    overlayToasts();  // a frame later, still behind: drawn (for an overlay snapshot), its time not started
    const bool waits = g_toasts.size() == 1 && g_toasts[0].until == 0 && g_building.size() == 3;
    g_front = true;
    overlayBeginFrame();
    overlayToasts();
    const bool starts = g_toasts.size() == 1 && g_toasts[0].until > GetTickCount64() && g_building.size() == 3 &&
                        g_building[2].str == L"Sent while the game is behind another window";
    printf("%s a toast's time starts only once the game is in front\n", waits && starts ? "pass" : "FAIL");
    ok = ok && waits && starts;

    // The real test behind g_toastsSeen: seen only while the window the overlay thread found and published is in
    // front. A window of ours, shown without being activated, is found but not in front. Last: the thread keeps running.
    HWND fg = GetForegroundWindow();
    g_owner = fg;
    const bool front = !fg || IsIconic(fg) || toastsSeen() || GetForegroundWindow() != fg;  // none in front: CI
    g_owner = nullptr;
    const bool none = !toastsSeen();
    HWND game = CreateWindowExW(WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW, L"STATIC", L"", WS_POPUP, 0, 0, 64, 64, nullptr,
                                nullptr, nullptr, nullptr);
    ShowWindow(game, SW_SHOWNOACTIVATE);
    overlayStart();
    for (ULONGLONG end = GetTickCount64() + 10000; g_owner.load() != game && GetTickCount64() < end;) Sleep(10);
    const bool published = game && g_owner.load() == game;
    const bool behind = GetForegroundWindow() == game || !toastsSeen();  // found, but not in front: not seen
    printf("%s toasts are seen only while the window the overlay thread found is in front\n",
           front && none && published && behind ? "pass" : "FAIL");
    ok = ok && front && none && published && behind;
    printf("%s: %zu items, texture %d\n", ok ? "PASS" : "FAIL", items, tex);
    return ok ? 0 : 1;
}
