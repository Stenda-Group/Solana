// The 2D overlay plugins draw with (drawRect / drawText / drawImage) and the
// notifications (showNotification).
//
// GTA VI's scripts have no drawing natives (its UI is data-bound), so ViceHook
// draws on its own: a click-through, layered, topmost window owned by the
// game window, painted with Direct2D/DirectWrite into a premultiplied DIB and
// shown with UpdateLayeredWindow. VIctory runs borderless (never exclusive
// full screen), so the window shows above the game. It is hidden whenever the
// draw list is empty, so it costs nothing while no menu is open.
//
// Where Direct2D has no DC render target (Wine, whose d2d1 needs a Direct3D 10
// device the prefix may not give it), the same list is painted in software:
// rectangles and images straight into the DIB, text with GDI. Only the box around
// what is drawn is painted and shown (the window is moved and sized to it), so
// a small menu costs a small repaint, not a whole 4K frame.
#define VICEHOOK_BUILDING
#include <windows.h>
#include <d2d1.h>
#include <dwrite.h>
#include <wincodec.h>

#include <algorithm>
#include <atomic>
#include <cmath>
#include <map>
#include <mutex>
#include <string>
#include <vector>

#include "core.h"
#include "../sdk/inc/main.h"

#pragma comment(lib, "d2d1.lib")
#pragma comment(lib, "dwrite.lib")
#pragma comment(lib, "windowscodecs.lib")

namespace {

enum Kind { RECT_, TEXT_, IMAGE_ };
struct Item {
    Kind kind;
    float x, y, w, h;  // text: x, y, -, size
    uint32_t rgba;     // image: opacity in the low byte
    int align;         // image: texture id
    std::wstring str;
    bool operator==(const Item& o) const {
        return kind == o.kind && x == o.x && y == o.y && w == o.w && h == o.h && rgba == o.rgba && align == o.align &&
               str == o.str;
    }
};

std::mutex g_lock;
std::vector<Item> g_building;   // script thread
std::vector<Item> g_published;  // read by the overlay thread
bool g_dirty;
HANDLE g_wake;

// Textures: paths from createTexture (any thread), decoded on the overlay thread.
struct Texture {
    std::wstring path;
    ID2D1Bitmap* bitmap = nullptr;
    bool failed = false;
};
std::mutex g_texLock;
std::vector<Texture> g_textures;

struct Toast {
    std::wstring text;
    ULONGLONG until;  // 0 until it can first be seen: plugins load, and may toast, about 45 s before the game's first
                      // frame, and the player may be in another window
};
std::mutex g_toastLock;
std::vector<Toast> g_toasts;
constexpr ULONGLONG kToastMs = 4500, kFadeMs = 400;
constexpr size_t kToastsShown = 5, kToastsQueued = 16;

// The user's locale for DirectWrite, so text in another script (ViceMenu's zh-CN) takes the user's glyph forms.
const wchar_t* userLocale() {
    static wchar_t name[LOCALE_NAME_MAX_LENGTH] = L"";
    if (!*name && !GetUserDefaultLocaleName(name, LOCALE_NAME_MAX_LENGTH)) wcscpy_s(name, L"en-us");
    return name;
}

std::wstring wide(const char* utf8) {
    int n = MultiByteToWideChar(CP_UTF8, 0, utf8, -1, nullptr, 0);
    std::wstring s(n > 0 ? n - 1 : 0, L'\0');
    if (n > 1) MultiByteToWideChar(CP_UTF8, 0, utf8, -1, s.data(), n);
    return s;
}

HWND findGameWindow() {
    struct Best { HWND hwnd; long area; } best{nullptr, 0};
    EnumWindows([](HWND h, LPARAM p) -> BOOL {
        DWORD pid = 0;
        GetWindowThreadProcessId(h, &pid);
        if (pid != GetCurrentProcessId() || !IsWindowVisible(h)) return TRUE;
        wchar_t cls[64];
        GetClassNameW(h, cls, 64);
        if (wcscmp(cls, L"ConsoleWindowClass") == 0 || wcscmp(cls, L"ViceHookOverlay") == 0) return TRUE;
        RECT r;
        GetClientRect(h, &r);
        long area = (r.right - r.left) * (r.bottom - r.top);
        auto b = reinterpret_cast<Best*>(p);
        if (area > b->area) *b = {h, area};
        return TRUE;
    }, reinterpret_cast<LPARAM>(&best));
    return best.hwnd;
}

D2D1_COLOR_F colour(uint32_t rgba) {
    return D2D1::ColorF(((rgba >> 24) & 0xFF) / 255.f, ((rgba >> 16) & 0xFF) / 255.f, ((rgba >> 8) & 0xFF) / 255.f,
                        (rgba & 0xFF) / 255.f);
}

ID2D1Bitmap* decode(ID2D1RenderTarget* rt, IWICImagingFactory* wic, const std::wstring& path) {
    IWICBitmapDecoder* dec = nullptr;
    IWICBitmapFrameDecode* frame = nullptr;
    IWICFormatConverter* conv = nullptr;
    ID2D1Bitmap* bmp = nullptr;
    if (wic && SUCCEEDED(wic->CreateDecoderFromFilename(path.c_str(), nullptr, GENERIC_READ,
                                                        WICDecodeMetadataCacheOnDemand, &dec)) &&
        SUCCEEDED(dec->GetFrame(0, &frame)) && SUCCEEDED(wic->CreateFormatConverter(&conv)) &&
        SUCCEEDED(conv->Initialize(frame, GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, nullptr, 0,
                                   WICBitmapPaletteTypeMedianCut)))
        rt->CreateBitmapFromWicBitmap(conv, nullptr, &bmp);
    if (conv) conv->Release();
    if (frame) frame->Release();
    if (dec) dec->Release();
    return bmp;
}

ID2D1Bitmap* texture(ID2D1RenderTarget* rt, IWICImagingFactory* wic, int id) {
    std::wstring path;
    {
        std::lock_guard<std::mutex> lock(g_texLock);
        if (id < 0 || id >= static_cast<int>(g_textures.size())) return nullptr;
        auto& t = g_textures[id];
        if (t.bitmap || t.failed) return t.bitmap;
        path = t.path;
    }
    ID2D1Bitmap* bmp = decode(rt, wic, path);
    if (!bmp) vhLog("overlay: could not decode texture %d", id);
    std::lock_guard<std::mutex> lock(g_texLock);
    g_textures[id].bitmap = bmp;
    g_textures[id].failed = !bmp;
    return bmp;
}

// Paints a draw list on a w x h target (between BeginDraw and EndDraw).
void paint(ID2D1RenderTarget* rt, IDWriteFactory* dw, IWICImagingFactory* wic, const std::vector<Item>& items, int w,
           int h) {
    rt->Clear(D2D1::ColorF(0, 0, 0, 0));
    ID2D1SolidColorBrush* brush = nullptr;
    rt->CreateSolidColorBrush(D2D1::ColorF(1, 1, 1, 1), &brush);
    if (!brush) return;
    for (auto& it : items) {
        if (it.kind == IMAGE_) {
            ID2D1Bitmap* bmp = texture(rt, wic, it.align);
            if (!bmp) continue;
            D2D1_SIZE_F sz = bmp->GetSize();
            float x = it.x * w, y = it.y * h, bw = it.w * w;
            float bh = it.h > 0 ? it.h * h : sz.width > 0 ? bw * sz.height / sz.width : 0;
            rt->DrawBitmap(bmp, D2D1::RectF(x, y, x + bw, y + bh), (it.rgba & 0xFF) / 255.f,
                           D2D1_BITMAP_INTERPOLATION_MODE_LINEAR);
            continue;
        }
        brush->SetColor(colour(it.rgba));
        if (it.kind == RECT_) {
            rt->FillRectangle(D2D1::RectF(it.x * w, it.y * h, (it.x + it.w) * w, (it.y + it.h) * h), brush);
            continue;
        }
        IDWriteTextFormat* fmt = nullptr;
        float px = std::max(6.f, it.h * h);
        if (FAILED(dw->CreateTextFormat(L"Segoe UI", nullptr, DWRITE_FONT_WEIGHT_SEMI_BOLD, DWRITE_FONT_STYLE_NORMAL,
                                        DWRITE_FONT_STRETCH_NORMAL, px, userLocale(), &fmt)))
            continue;
        fmt->SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
        fmt->SetTextAlignment(it.align == 1   ? DWRITE_TEXT_ALIGNMENT_CENTER
                              : it.align == 2 ? DWRITE_TEXT_ALIGNMENT_TRAILING
                                              : DWRITE_TEXT_ALIGNMENT_LEADING);
        float x = it.x * w, y = it.y * h, span = static_cast<float>(w);
        D2D1_RECT_F box = it.align == 1   ? D2D1::RectF(x - span, y, x + span, y + px * 2)
                          : it.align == 2 ? D2D1::RectF(x - span, y, x, y + px * 2)
                                          : D2D1::RectF(x, y, x + span, y + px * 2);
        rt->DrawText(it.str.c_str(), static_cast<UINT32>(it.str.size()), fmt, box, brush);
        fmt->Release();
    }
    brush->Release();
}

// ---- Software painting (no Direct2D DC render target) ---------------------
// The DIB is top-down 32-bit premultiplied BGRA, as UpdateLayeredWindow takes it.
struct Soft {
    uint32_t* px = nullptr;  // the DIB: the box being painted
    int w = 0, h = 0;        // its size
    int ox = 0, oy = 0;      // its top left in the window
    int fw = 0, fh = 0;      // the window's size (what the items' 0..1 coordinates are of)
    // Text: drawn white on black with GDI into a scratch DIB, whose brightness is the coverage.
    HDC dc = nullptr;
    HBITMAP scratch = nullptr;
    uint32_t* scratchPx = nullptr;
    int sw = 0, sh = 0;
    std::map<int, HFONT> fonts;
    // Images: decoded once to premultiplied BGRA, by texture id.
    struct Image {
        int w = 0, h = 0;
        std::vector<uint32_t> px;
        bool failed = false;
    };
    std::map<int, Image> images;
};

// Source over, src premultiplied (each 0..255).
inline void over(uint32_t& d, uint32_t sb, uint32_t sg, uint32_t sr, uint32_t sa) {
    const uint32_t ia = 255 - sa;
    const uint32_t db = d & 0xFF, dg = (d >> 8) & 0xFF, dr = (d >> 16) & 0xFF, da = d >> 24;
    d = ((sa + (da * ia + 127) / 255) << 24) | ((sr + (dr * ia + 127) / 255) << 16) |
        ((sg + (dg * ia + 127) / 255) << 8) | (sb + (db * ia + 127) / 255);
}

// rgba with its alpha scaled by cover (0..255), premultiplied, onto d.
inline void overColour(uint32_t& d, uint32_t rgba, uint32_t cover) {
    const uint32_t a = ((rgba & 0xFF) * cover + 127) / 255;
    if (!a) return;
    over(d, (((rgba >> 8) & 0xFF) * a + 127) / 255, (((rgba >> 16) & 0xFF) * a + 127) / 255,
         (((rgba >> 24) & 0xFF) * a + 127) / 255, a);
}

void softRect(Soft& s, const Item& it) {
    const int x0 = std::max(0, static_cast<int>(it.x * s.fw + 0.5f) - s.ox);
    const int y0 = std::max(0, static_cast<int>(it.y * s.fh + 0.5f) - s.oy);
    const int x1 = std::min(s.w, static_cast<int>((it.x + it.w) * s.fw + 0.5f) - s.ox);
    const int y1 = std::min(s.h, static_cast<int>((it.y + it.h) * s.fh + 0.5f) - s.oy);
    for (int y = y0; y < y1; y++)
        for (int x = x0; x < x1; x++) overColour(s.px[static_cast<size_t>(y) * s.w + x], it.rgba, 255);
}

HFONT softFont(Soft& s, int px) {
    auto f = s.fonts.find(px);
    if (f != s.fonts.end()) return f->second;
    HFONT font = CreateFontW(-px, 0, 0, 0, FW_SEMIBOLD, FALSE, FALSE, FALSE, DEFAULT_CHARSET, OUT_TT_PRECIS,
                             CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");
    s.fonts[px] = font;
    return font;
}

// A text item's box in window pixels: top left in *x, *y, size in *ext (2 px around the glyphs for their
// antialiasing). Leaves its font selected in s.dc. False for none.
bool softTextBox(Soft& s, const Item& it, int* x, int* y, SIZE* ext) {
    if (it.str.empty()) return false;
    const int px = static_cast<int>(std::max(6.f, it.h * s.fh) + 0.5f);
    SelectObject(s.dc, softFont(s, px));
    if (!GetTextExtentPoint32W(s.dc, it.str.c_str(), static_cast<int>(it.str.size()), ext)) return false;
    int x0 = static_cast<int>(it.x * s.fw + 0.5f) - 2;
    if (it.align == 1) x0 -= ext->cx / 2;
    else if (it.align == 2) x0 -= ext->cx;
    *x = x0;
    *y = static_cast<int>(it.y * s.fh + 0.5f) - 2;
    ext->cx = std::min(static_cast<int>(ext->cx) + 4, s.fw);
    ext->cy = std::min(static_cast<int>(ext->cy) + 4, s.fh);
    return ext->cx > 0 && ext->cy > 0;
}

void softText(Soft& s, const Item& it) {
    int tx, ty;
    SIZE ext{};
    if (!softTextBox(s, it, &tx, &ty, &ext)) return;
    const int tw = ext.cx, th = ext.cy;
    if (tw > s.sw || th > s.sh) {
        HBITMAP fresh = nullptr;
        const int nw = std::max(tw, s.sw), nh = std::max(th, s.sh);
        BITMAPINFO bi{};
        bi.bmiHeader = {sizeof(BITMAPINFOHEADER), nw, -nh, 1, 32, BI_RGB};
        void* bits = nullptr;
        fresh = CreateDIBSection(s.dc, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
        if (!fresh) return;
        SelectObject(s.dc, fresh);
        if (s.scratch) DeleteObject(s.scratch);
        s.scratch = fresh;
        s.scratchPx = static_cast<uint32_t*>(bits);
        s.sw = nw;
        s.sh = nh;
    }
    for (int y = 0; y < th; y++) std::fill_n(s.scratchPx + static_cast<size_t>(y) * s.sw, tw, 0u);
    SetBkMode(s.dc, TRANSPARENT);
    SetTextColor(s.dc, RGB(255, 255, 255));
    TextOutW(s.dc, 2, 2, it.str.c_str(), static_cast<int>(it.str.size()));
    GdiFlush();
    const int x0 = tx - s.ox, y0 = ty - s.oy;
    for (int y = 0; y < th; y++) {
        const int dy = y0 + y;
        if (dy < 0 || dy >= s.h) continue;
        const uint32_t* row = s.scratchPx + static_cast<size_t>(y) * s.sw;
        for (int x = 0; x < tw; x++) {
            const int dx = x0 + x;
            if (dx < 0 || dx >= s.w) continue;
            const uint32_t c = row[x];
            const uint32_t cover = std::max({c & 0xFF, (c >> 8) & 0xFF, (c >> 16) & 0xFF});
            if (cover) overColour(s.px[static_cast<size_t>(dy) * s.w + dx], it.rgba, cover);
        }
    }
}

Soft::Image* softImage(Soft& s, IWICImagingFactory* wic, int id) {
    auto found = s.images.find(id);
    if (found != s.images.end()) return found->second.failed ? nullptr : &found->second;
    Soft::Image& img = s.images[id];
    img.failed = true;
    std::wstring path;
    {
        std::lock_guard<std::mutex> lock(g_texLock);
        if (id < 0 || id >= static_cast<int>(g_textures.size())) return nullptr;
        path = g_textures[id].path;
    }
    IWICBitmapDecoder* dec = nullptr;
    IWICBitmapFrameDecode* frame = nullptr;
    IWICFormatConverter* conv = nullptr;
    UINT w = 0, h = 0;
    if (wic && SUCCEEDED(wic->CreateDecoderFromFilename(path.c_str(), nullptr, GENERIC_READ,
                                                        WICDecodeMetadataCacheOnDemand, &dec)) &&
        SUCCEEDED(dec->GetFrame(0, &frame)) && SUCCEEDED(wic->CreateFormatConverter(&conv)) &&
        SUCCEEDED(conv->Initialize(frame, GUID_WICPixelFormat32bppPBGRA, WICBitmapDitherTypeNone, nullptr, 0,
                                   WICBitmapPaletteTypeMedianCut)) &&
        SUCCEEDED(conv->GetSize(&w, &h)) && w && h) {
        img.px.resize(static_cast<size_t>(w) * h);
        if (SUCCEEDED(conv->CopyPixels(nullptr, w * 4, w * h * 4, reinterpret_cast<BYTE*>(img.px.data())))) {
            img.w = static_cast<int>(w);
            img.h = static_cast<int>(h);
            img.failed = false;
        }
    }
    if (conv) conv->Release();
    if (frame) frame->Release();
    if (dec) dec->Release();
    if (img.failed) vhLog("overlay: could not decode texture %d", id);
    return img.failed ? nullptr : &img;
}

void softImageItem(Soft& s, IWICImagingFactory* wic, const Item& it) {
    Soft::Image* img = softImage(s, wic, it.align);
    if (!img) return;
    const float bw = it.w * s.fw, bh = it.h > 0 ? it.h * s.fh : bw * img->h / img->w;
    const int x0 = static_cast<int>(it.x * s.fw + 0.5f) - s.ox, y0 = static_cast<int>(it.y * s.fh + 0.5f) - s.oy;
    const int iw = static_cast<int>(bw + 0.5f), ih = static_cast<int>(bh + 0.5f);
    const uint32_t opacity = it.rgba & 0xFF;
    for (int y = std::max(0, -y0); y < ih && y0 + y < s.h; y++) {
        const uint32_t* srow = img->px.data() + static_cast<size_t>(std::min(img->h - 1, y * img->h / ih)) * img->w;
        uint32_t* drow = s.px + static_cast<size_t>(y0 + y) * s.w;
        for (int x = std::max(0, -x0); x < iw && x0 + x < s.w; x++) {
            const uint32_t c = srow[std::min(img->w - 1, x * img->w / iw)];
            const uint32_t a = ((c >> 24) * opacity + 127) / 255;
            if (!a) continue;
            over(drow[x0 + x], ((c & 0xFF) * opacity + 127) / 255, (((c >> 8) & 0xFF) * opacity + 127) / 255,
                 (((c >> 16) & 0xFF) * opacity + 127) / 255, a);
        }
    }
}

// The box (window pixels) around everything the list draws, inside the window. False: nothing shows.
bool softBounds(Soft& s, IWICImagingFactory* wic, const std::vector<Item>& items, RECT* box) {
    LONG l = LONG_MAX, t = LONG_MAX, r = LONG_MIN, b = LONG_MIN;
    auto add = [&](float x0, float y0, float x1, float y1) {
        l = std::min(l, static_cast<LONG>(std::floor(x0)));
        t = std::min(t, static_cast<LONG>(std::floor(y0)));
        r = std::max(r, static_cast<LONG>(std::ceil(x1)) + 1);
        b = std::max(b, static_cast<LONG>(std::ceil(y1)) + 1);
    };
    for (auto& it : items) {
        if (it.kind == RECT_) {
            add(it.x * s.fw, it.y * s.fh, (it.x + it.w) * s.fw, (it.y + it.h) * s.fh);
        } else if (it.kind == TEXT_) {
            int x, y;
            SIZE ext{};
            if (softTextBox(s, it, &x, &y, &ext)) add(static_cast<float>(x), static_cast<float>(y),
                                                      static_cast<float>(x + ext.cx), static_cast<float>(y + ext.cy));
        } else if (Soft::Image* img = softImage(s, wic, it.align)) {
            const float bw = it.w * s.fw, bh = it.h > 0 ? it.h * s.fh : bw * img->h / img->w;
            add(it.x * s.fw, it.y * s.fh, it.x * s.fw + bw, it.y * s.fh + bh);
        }
    }
    l = std::max(l, 0L);
    t = std::max(t, 0L);
    r = std::min(r, static_cast<LONG>(s.fw));
    b = std::min(b, static_cast<LONG>(s.fh));
    if (l >= r || t >= b) return false;
    *box = {l, t, r, b};
    return true;
}

void softPaint(Soft& s, IWICImagingFactory* wic, const std::vector<Item>& items) {
    std::fill_n(s.px, static_cast<size_t>(s.w) * s.h, 0u);
    for (auto& it : items) {
        if (it.kind == RECT_) softRect(s, it);
        else if (it.kind == TEXT_) softText(s, it);
        else softImageItem(s, wic, it);
    }
}

// Wine's d2d1 makes a DC render target on a Direct3D 10.1 device, which Wine's d3d10core gets from dxgi.dll's
// DXGID3D10CreateDevice. A dxgi.dll without that export (DXVK's, which Wine setups load in place of Wine's own)
// does not fail the call: Wine aborts the whole process at it. So look before asking Direct2D. Under Wine only
// (ntdll exports wine_get_version): on Windows, loading dxgi.dll by bare name could load a game-folder proxy
// (ReShade, DXVK, Streamline) early, and one without the export would turn drawing to GDI for nothing.
bool dxgiCanMakeD3D10Device() {
    if (!GetProcAddress(GetModuleHandleW(L"ntdll.dll"), "wine_get_version")) return true;
    HMODULE dxgi = GetModuleHandleW(L"dxgi.dll");
    if (!dxgi) dxgi = LoadLibraryW(L"dxgi.dll");  // kept loaded: the game loads it anyway
    return dxgi && GetProcAddress(dxgi, "DXGID3D10CreateDevice");
}

std::atomic<bool> g_snapAsked;
std::atomic<HWND> g_owner;  // the game window the overlay covers (overlay thread)

// The overlay shows only while the game window is in front: the overlay thread hides it otherwise.
bool inViewOf(HWND owner) { return owner && !IsIconic(owner) && GetForegroundWindow() == owner; }
// Whether a toast drawn now can be seen; its time starts only then. overlaytest, with no game window, sets its own.
bool toastsSeen() { return inViewOf(g_owner.load()); }
bool (*g_toastsSeen)() = toastsSeen;

// The overlay's own picture, as it goes to the window: ViceOverlay.png beside ViceHook.dll (premultiplied BGRA, the
// part with something drawn on it, at its place in the game window logged). For pictures of the menu: a capture of
// the game window doesn't see the overlay, and a capture of the screen would take whatever else is on it.
void saveSnapshot(IWICImagingFactory* wic, void* bits, int w, int h, POINT at) {
    std::wstring path = vhDir() + L"\\ViceOverlay.png";
    IWICBitmap* bmp = nullptr;
    IWICStream* stream = nullptr;
    IWICBitmapEncoder* enc = nullptr;
    IWICBitmapFrameEncode* frame = nullptr;
    WICPixelFormatGUID fmt = GUID_WICPixelFormat32bppPBGRA;
    bool ok = wic && bits &&
              SUCCEEDED(wic->CreateBitmapFromMemory(w, h, GUID_WICPixelFormat32bppPBGRA, w * 4, w * h * 4,
                                                    static_cast<BYTE*>(bits), &bmp)) &&
              SUCCEEDED(wic->CreateStream(&stream)) && SUCCEEDED(stream->InitializeFromFilename(path.c_str(), GENERIC_WRITE)) &&
              SUCCEEDED(wic->CreateEncoder(GUID_ContainerFormatPng, nullptr, &enc)) &&
              SUCCEEDED(enc->Initialize(stream, WICBitmapEncoderNoCache)) && SUCCEEDED(enc->CreateNewFrame(&frame, nullptr)) &&
              SUCCEEDED(frame->Initialize(nullptr)) && SUCCEEDED(frame->SetSize(w, h)) &&
              SUCCEEDED(frame->SetPixelFormat(&fmt)) && SUCCEEDED(frame->WriteSource(bmp, nullptr)) &&
              SUCCEEDED(frame->Commit()) && SUCCEEDED(enc->Commit());
    for (IUnknown* u : {static_cast<IUnknown*>(frame), static_cast<IUnknown*>(enc), static_cast<IUnknown*>(stream),
                        static_cast<IUnknown*>(bmp)})
        if (u) u->Release();
    if (ok) vhLog("overlay: saved ViceOverlay.png, %dx%d at %ld,%ld in the game window", w, h, at.x, at.y);
    else vhLog("overlay: ViceOverlay.png not saved");
}

DWORD WINAPI overlayThread(void*) {
    WNDCLASSW wc{};
    wc.lpfnWndProc = DefWindowProcW;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.lpszClassName = L"ViceHookOverlay";
    RegisterClassW(&wc);

    ID2D1Factory* d2d = nullptr;
    IDWriteFactory* dw = nullptr;
    bool soft = FAILED(D2D1CreateFactory(D2D1_FACTORY_TYPE_SINGLE_THREADED, &d2d)) ||
                FAILED(DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED, __uuidof(IDWriteFactory),
                                           reinterpret_cast<IUnknown**>(&dw)));
    IWICImagingFactory* wic = nullptr;
    if (FAILED(CoInitializeEx(nullptr, COINIT_MULTITHREADED)) ||
        FAILED(CoCreateInstance(CLSID_WICImagingFactory, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&wic))))
        vhLog("overlay: no Windows Imaging Component, images are off");
    auto props = D2D1::RenderTargetProperties(D2D1_RENDER_TARGET_TYPE_DEFAULT,
                                              D2D1::PixelFormat(DXGI_FORMAT_B8G8R8A8_UNORM, D2D1_ALPHA_MODE_PREMULTIPLIED));
    ID2D1DCRenderTarget* rt = nullptr;
    const bool noD3D10 = !soft && !dxgiCanMakeD3D10Device();
    if (!soft && !noD3D10 && FAILED(d2d->CreateDCRenderTarget(&props, &rt))) rt = nullptr;
    if (rt) {
        rt->SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE);
    } else {
        soft = true;
        vhLog(noD3D10 ? "overlay: dxgi.dll has no DXGID3D10CreateDevice (DXVK's?), which Direct2D's DC target needs: "
                        "drawing in software, text with GDI"
                      : "overlay: no Direct2D DC target here (Wine?): drawing in software, text with GDI");
    }
    Soft sw;

    HWND overlay = nullptr, owner = nullptr;
    HDC mem = CreateCompatibleDC(nullptr);
    sw.dc = CreateCompatibleDC(nullptr);
    HBITMAP dib = nullptr;
    void* dibBits = nullptr;
    int dibW = 0, dibH = 0;
    bool shown = false;
    bool again = false;  // paint once more on the next pass (just shown)
    std::vector<Item> items;

    for (;;) {
        WaitForSingleObject(g_wake, again ? 30 : 250);
        MSG m;
        while (PeekMessageW(&m, nullptr, 0, 0, PM_REMOVE)) DispatchMessageW(&m);
        bool dirty;
        {
            std::lock_guard<std::mutex> lock(g_lock);
            dirty = g_dirty;
            g_dirty = false;
            if (dirty) items = g_published;
        }
        if (!owner || !IsWindow(owner)) {
            owner = findGameWindow();
            g_owner = owner;
            if (overlay) DestroyWindow(overlay);
            overlay = nullptr;
            if (!owner) continue;
            overlay = CreateWindowExW(WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW |
                                          WS_EX_TOPMOST,
                                      L"ViceHookOverlay", L"ViceHook", WS_POPUP, 0, 0, 1, 1, owner, nullptr,
                                      wc.hInstance, nullptr);
            shown = false;
            vhLog("overlay: on window %p", owner);
        }
        const bool snap = g_snapAsked.load();  // a snapshot is painted even while the game is not in front (not shown)
        const bool inView = inViewOf(owner);
        if (items.empty() || (!inView && !snap)) {
            if (shown) ShowWindow(overlay, SW_HIDE);
            shown = false;
            continue;
        }
        RECT cr;
        GetClientRect(owner, &cr);
        POINT org{0, 0};
        ClientToScreen(owner, &org);
        int w = cr.right, h = cr.bottom;
        if (w <= 0 || h <= 0) continue;
        // Repaint on a new list, on coming back into view, or when the window moved or resized.
        static POINT lastOrg;
        static int lastW, lastH;
        bool moved = org.x != lastOrg.x || org.y != lastOrg.y || w != lastW || h != lastH;
        lastOrg = org;
        lastW = w;
        lastH = h;
        if (!dirty && shown && !moved && !again && !snap) continue;
        again = false;
        // Only the box around what is drawn is painted and shown, Direct2D too (Solana patch): a whole-window
        // layered window repainted up to 30 times a second cost the game frames, and frame generation its smoothness.
        RECT box{0, 0, w, h};
        sw.fw = w;
        sw.fh = h;
        if (!softBounds(sw, wic, items, &box)) {
            if (shown) ShowWindow(overlay, SW_HIDE);
            shown = false;
            continue;
        }
        if (!soft) {  // DirectWrite sets text a little wider than GDI measures it
            box = {std::max(box.left - 8, 0L), std::max(box.top - 4, 0L), std::min(box.right + 8, static_cast<LONG>(w)),
                   std::min(box.bottom + 4, static_cast<LONG>(h))};
        }
        const int bw = box.right - box.left, bh = box.bottom - box.top;
        if (bw != dibW || bh != dibH) {
            BITMAPINFO bi{};
            bi.bmiHeader = {sizeof(BITMAPINFOHEADER), bw, -bh, 1, 32, BI_RGB};
            void* bits = nullptr;
            HBITMAP fresh = CreateDIBSection(mem, &bi, DIB_RGB_COLORS, &bits, nullptr, 0);
            if (!fresh) continue;
            SelectObject(mem, fresh);  // before deleting the old one: a selected bitmap cannot be deleted
            if (dib) DeleteObject(dib);
            dib = fresh;
            dibBits = bits;
            dibW = bw;
            dibH = bh;
        }
        if (soft) {
            sw.px = static_cast<uint32_t*>(dibBits);
            sw.w = bw;
            sw.h = bh;
            sw.ox = box.left;
            sw.oy = box.top;
            softPaint(sw, wic, items);
            GdiFlush();
        } else {
            RECT all{0, 0, bw, bh};
            rt->BindDC(mem, &all);
            rt->BeginDraw();
            rt->SetTransform(D2D1::Matrix3x2F::Translation(static_cast<float>(-box.left), static_cast<float>(-box.top)));
            paint(rt, dw, wic, items, w, h);
            rt->SetTransform(D2D1::Matrix3x2F::Identity());
            rt->EndDraw();
        }

        if (g_snapAsked.exchange(false)) saveSnapshot(wic, dibBits, bw, bh, POINT{box.left, box.top});
        if (!inView) {
            if (shown) ShowWindow(overlay, SW_HIDE);
            shown = false;
            continue;
        }
        POINT src{0, 0};
        POINT dst{org.x + box.left, org.y + box.top};
        SIZE size{bw, bh};
        BLENDFUNCTION blend{AC_SRC_OVER, 0, 255, AC_SRC_ALPHA};
        // Shown before the picture goes in, and painted once more after: Wine's Wayland driver gives a
        // window its surface when it is shown, and a picture handed over while it was hidden never
        // appears (a menu that does not change then stays invisible until something on it changes).
        if (!shown) {
            ShowWindow(overlay, SW_SHOWNOACTIVATE);
            again = true;
        }
        UpdateLayeredWindow(overlay, nullptr, &dst, &size, mem, &src, 0, &blend, ULW_ALPHA);
        shown = true;
    }
}

}  // namespace

void overlaySnapshot() { g_snapAsked = true; }

void overlayStart() {
    g_wake = CreateEventW(nullptr, FALSE, FALSE, nullptr);
    if (HANDLE t = CreateThread(nullptr, 0, overlayThread, nullptr, 0, nullptr)) CloseHandle(t);
}

void overlayBeginFrame() { g_building.clear(); }

// Bottom left, newest at the bottom; each fades out at the end. The 5 oldest are drawn, and the rest wait their turn.
// A toast's time starts when it can first be seen: not while the player is in another window, where the overlay hides.
void overlayToasts() {
    const bool seen = g_toastsSeen();
    std::lock_guard<std::mutex> lock(g_toastLock);
    ULONGLONG now = GetTickCount64();
    g_toasts.erase(std::remove_if(g_toasts.begin(), g_toasts.end(),
                                  [&](const Toast& t) { return t.until && now >= t.until; }),
                   g_toasts.end());
    const size_t shown = std::min(g_toasts.size(), kToastsShown);
    for (size_t i = 0; seen && i < shown; i++)
        if (!g_toasts[i].until) g_toasts[i].until = now + kToastMs;
    float y = 0.86f;
    for (auto it = g_toasts.rend() - shown; it != g_toasts.rend(); ++it, y -= 0.046f) {
        ULONGLONG left = it->until - now;
        float fade = left < kFadeMs ? static_cast<float>(left) / kFadeMs : 1.f;
        auto alpha = [&](uint32_t rgba) { return (rgba & 0xFFFFFF00) | static_cast<uint32_t>((rgba & 0xFF) * fade); };
        g_building.push_back({RECT_, 0.015f, y, 0.30f, 0.040f, alpha(0x0E1118E8), 0, {}});
        g_building.push_back({RECT_, 0.015f, y, 0.004f, 0.040f, alpha(0xFF3E9AFF), 0, {}});
        g_building.push_back({TEXT_, 0.026f, y + 0.009f, 0, 0.019f, alpha(0xF2F2F7FF), 0, it->text});
    }
}

void overlayEndFrame() {
    std::lock_guard<std::mutex> lock(g_lock);
    if (g_building == g_published) return;  // nothing changed: no repaint
    g_published.swap(g_building);
    g_dirty = true;
    SetEvent(g_wake);
}

VH_API void drawRect(float x, float y, float w, float h, uint32_t rgba) {
    if ((rgba & 0xFF) == 0) return;
    g_building.push_back({RECT_, x, y, w, h, rgba, 0, {}});
}

VH_API void drawText(const char* utf8, float x, float y, float size, uint32_t rgba, int align) {
    if (!utf8 || (rgba & 0xFF) == 0) return;
    g_building.push_back({TEXT_, x, y, 0, size, rgba, align, wide(utf8)});
}

VH_API int createTexture(const char* utf8Path) {
    if (!utf8Path) return -1;
    std::wstring p = wide(utf8Path);
    bool relative = p.size() < 2 || (p[1] != L':' && p[0] != L'\\' && p[0] != L'/');
    if (relative) p = vhDir() + L"\\" + p;
    if (GetFileAttributesW(p.c_str()) == INVALID_FILE_ATTRIBUTES) {
        vhLog("createTexture: no file %s", utf8Path);
        return -1;
    }
    std::lock_guard<std::mutex> lock(g_texLock);
    g_textures.push_back({p});
    return static_cast<int>(g_textures.size() - 1);
}

VH_API void drawImage(int texture, float x, float y, float w, float h, float opacity) {
    auto a = static_cast<uint32_t>(std::clamp(opacity, 0.f, 1.f) * 255.f + 0.5f);
    if (texture < 0 || a == 0) return;
    g_building.push_back({IMAGE_, x, y, w, h, a, texture, {}});
}

VH_API void showNotification(const char* utf8) {
    if (!utf8 || !*utf8) return;
    std::lock_guard<std::mutex> lock(g_toastLock);
    // Once every toast has started, a new one pushes out the oldest. While some wait (sent before the game's first
    // frame, while the player is in another window, or in a burst), it queues behind them, so none is dropped unseen
    // (up to 16).
    if (g_toasts.size() >= kToastsQueued || (g_toasts.size() >= kToastsShown && g_toasts.back().until))
        g_toasts.erase(g_toasts.begin());
    g_toasts.push_back({wide(utf8), 0});
}
