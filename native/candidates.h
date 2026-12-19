#pragma once
#include "common.h"
#include <algorithm>
#include <commctrl.h>

// A real list box exposes the candidates and current selection to Windows.
// Let the text host keep keyboard focus, including during a pointer selection.
class CandidateList {
    HWND window = nullptr, list = nullptr, receiver = nullptr;
    HFONT font = nullptr, counterFont = nullptr, symbolFont = nullptr;
    int dpi = 96, row = 0, width = 0, height = 0, selected = -1, clicked = -1;
    std::vector<std::wstring> items;

    int px(int value) const { return MulDiv(value, dpi, 96); }
    HFONT makeFont(int size, const wchar_t* face) const {
        return CreateFontW(-px(size), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE, DEFAULT_CHARSET,
                           OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH, face);
    }

    static void rounded(HDC dc, RECT rect, int radius, COLORREF fill, COLORREF stroke) {
        auto pen = SelectObject(dc, GetStockObject(DC_PEN));
        auto brush = SelectObject(dc, GetStockObject(DC_BRUSH));
        SetDCPenColor(dc, stroke);
        SetDCBrushColor(dc, fill);
        RoundRect(dc, rect.left, rect.top, rect.right, rect.bottom, radius * 2, radius * 2);
        SelectObject(dc, brush);
        SelectObject(dc, pen);
    }

    void draw(const DRAWITEMSTRUCT& item) const {
        auto dc = item.hDC;
        RECT rect = item.rcItem;
        FillRect(dc, &rect, GetSysColorBrush(COLOR_WINDOW));
        if (item.itemID >= items.size()) return;
        bool active = (item.itemState & ODS_SELECTED) != 0;
        if (active) rounded(dc, rect, px(7), RGB(33,51,75), RGB(33,51,75));
        InflateRect(&rect, -px(10), 0);
        int state = SaveDC(dc);
        SetBkMode(dc, TRANSPARENT);
        SetTextColor(dc, active ? RGB(255,255,255) : GetSysColor(COLOR_WINDOWTEXT));
        constexpr UINT format = DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX;
        if (active) {
            wchar_t count[32]{};
            swprintf_s(count, L"%u / %u", item.itemID + 1, static_cast<unsigned>(items.size()));
            SelectObject(dc, counterFont);
            DrawTextW(dc, count, -1, &rect, format | DT_RIGHT);
            rect.right -= px(56);
        }
        const auto& text = items[item.itemID];
        // GDI doesn't render color emoji. Use the matching symbol glyph for
        // the preview only; keep the full emoji sequence in the list box.
        bool red = text == L"❗" || text == L"‼️" || text == L"⁉️";
        bool symbol = red || text == L"❕";
        if (red) SetTextColor(dc, active ? RGB(255,105,100) : RGB(213,46,46));
        SelectObject(dc, symbol ? symbolFont : font);
        DrawTextW(dc, text.c_str(), symbol ? 1 : -1, &rect, format | DT_END_ELLIPSIS);
        RestoreDC(dc, state);
    }

    static LRESULT CALLBACK frame(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR data) {
        auto self = reinterpret_cast<CandidateList*>(data);
        switch (msg) {
            case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
            case WM_ERASEBKGND: return 1;
            case WM_PAINT: {
                PAINTSTRUCT paint{};
                auto dc = BeginPaint(hwnd, &paint);
                RECT r{};
                GetClientRect(hwnd, &r);
                rounded(dc, r, self->px(10), GetSysColor(COLOR_WINDOW), RGB(203,210,220));
                EndPaint(hwnd, &paint);
                return 0;
            }
            case WM_DRAWITEM: self->draw(*reinterpret_cast<DRAWITEMSTRUCT*>(lp)); return TRUE;
            case WM_NCDESTROY:
                self->window = self->list = nullptr;
                break;
        }
        return DefSubclassProc(hwnd, msg, wp, lp);
    }

    static LRESULT CALLBACK pointer(HWND hwnd, UINT msg, WPARAM wp, LPARAM lp, UINT_PTR, DWORD_PTR data) {
        auto self = reinterpret_cast<CandidateList*>(data);
        switch (msg) {
            case WM_MOUSEACTIVATE: return MA_NOACTIVATE;
            case WM_SETCURSOR: SetCursor(LoadCursorW(nullptr, IDC_HAND)); return TRUE;
            case WM_LBUTTONDOWN: {
                auto hit = SendMessageW(hwnd, LB_ITEMFROMPOINT, 0, lp);
                if (!HIWORD(hit) && LOWORD(hit) < self->items.size()) {
                    self->clicked = LOWORD(hit);
                    PostMessageW(self->receiver, PickMessage, 0, 0);
                }
                return 0;
            }
            case WM_LBUTTONUP: case WM_LBUTTONDBLCLK: return 0;
        }
        return DefSubclassProc(hwnd, msg, wp, lp);
    }

    bool create(HWND owner) {
        window = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TOPMOST, L"STATIC", L"HamType 変換候補",
            WS_POPUP | WS_CLIPCHILDREN, 0, 0, 0, 0, owner, nullptr, module, nullptr);
        if (!window) return false;
        if (!SetWindowSubclass(window, frame, 1, reinterpret_cast<DWORD_PTR>(this))) {
            DestroyWindow(window);
            window = nullptr;
            return false;
        }
        list = CreateWindowExW(0, L"LISTBOX", nullptr, WS_VISIBLE | WS_CHILD | LBS_HASSTRINGS | LBS_OWNERDRAWFIXED |
            LBS_NOINTEGRALHEIGHT, 0, 0, 0, 0, window, nullptr, module, nullptr);
        if (list && SetWindowSubclass(list, pointer, 1, reinterpret_cast<DWORD_PTR>(this))) return true;
        DestroyWindow(window);
        return false;
    }

    void populate(int scale) {
        dpi = scale;
        row = px(34);
        if (font) DeleteObject(font);
        if (counterFont) DeleteObject(counterFont);
        if (symbolFont) DeleteObject(symbolFont);
        font = makeFont(17, L"Yu Gothic UI");
        counterFont = makeFont(12, L"Segoe UI");
        symbolFont = makeFont(19, L"Segoe UI Symbol");
        SendMessageW(list, LB_RESETCONTENT, 0, 0);
        SendMessageW(list, LB_SETITEMHEIGHT, 0, row);
        auto dc = GetDC(list);
        auto saved = SelectObject(dc, font);
        int longest = 0;
        for (const auto& text : items) {
            SIZE size{};
            GetTextExtentPoint32W(dc, text.c_str(), static_cast<int>(text.size()), &size);
            longest = std::max(longest, static_cast<int>(size.cx));
            SendMessageW(list, LB_ADDSTRING, 0, reinterpret_cast<LPARAM>(text.c_str()));
        }
        SelectObject(dc, saved);
        ReleaseDC(list, dc);
        int pad = px(5);
        width = std::clamp(longest + px(86), px(168), px(380));
        height = row * std::min(7, static_cast<int>(items.size())) + 2 * pad;
        auto shape = CreateRoundRectRgn(0, 0, width + 1, height + 1, px(20), px(20));
        if (shape && !SetWindowRgn(window, shape, FALSE)) DeleteObject(shape);
        MoveWindow(list, pad, pad, width - 2 * pad, height - 2 * pad, FALSE);
    }

public:
    static constexpr UINT PickMessage = WM_APP + 2;
    ~CandidateList() { close(); }
    void close() {
        if (window) DestroyWindow(window);
        if (font) DeleteObject(font);
        if (counterFont) DeleteObject(counterFont);
        if (symbolFont) DeleteObject(symbolFont);
        font = counterFont = symbolFont = nullptr;
        selected = clicked = -1;
        items.clear();
    }
    bool active() const { return !items.empty(); }
    int takeClick() {
        int index = clicked;
        clicked = -1;
        return window && IsWindowVisible(window) ? index : -1;
    }
    void update(HWND timer, std::vector<std::wstring>&& options, int index) {
        if (options.empty()) { close(); return; }
        receiver = timer;
        clicked = -1;
        if (items != options) {
            items = std::move(options);
            dpi = 0; // Re-measure when the host's DPI is known.
        }
        selected = index;
    }
    void hide() {
        if (window && IsWindowVisible(window)) ShowWindow(window, SW_HIDE);
    }
    void position(HWND owner, const RECT& anchor) {
        if (!active()) return;
        if (window && GetWindow(window, GW_OWNER) != owner) DestroyWindow(window);
        const bool fresh = !window;
        if (fresh && !create(owner)) return;
        int scale = static_cast<int>(GetDpiForWindow(owner));
        if (!scale) scale = 96;
        bool changed = fresh || dpi != scale || SendMessageW(list, LB_GETCURSEL, 0, 0) != selected;
        if (changed) {
            SendMessageW(list, WM_SETREDRAW, FALSE, 0);
            if (fresh || dpi != scale) populate(scale);
            SendMessageW(list, LB_SETCURSEL, selected, 0);
            int first = std::min(selected / 7 * 7, std::max(0, static_cast<int>(items.size()) - 7));
            SendMessageW(list, LB_SETTOPINDEX, first, 0);
            SendMessageW(list, WM_SETREDRAW, TRUE, 0);
        }
        MONITORINFO monitor{sizeof(monitor)};
        if (!GetMonitorInfoW(MonitorFromRect(&anchor, MONITOR_DEFAULTTONEAREST), &monitor)) return;
        const RECT& area = monitor.rcWork;
        LONG x = std::clamp(anchor.left, area.left, std::max(area.left, area.right - width));
        LONG y = anchor.bottom + px(4);
        if (y + height > area.bottom) y = anchor.top - height - px(4);
        y = std::clamp(y, area.top, std::max(area.top, area.bottom - height));
        RECT old{};
        GetWindowRect(window, &old);
        if (changed || !IsWindowVisible(window) || x != old.left || y != old.top) {
            SetWindowPos(window, HWND_TOPMOST, x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW);
            RedrawWindow(window, nullptr, nullptr, RDW_INVALIDATE | RDW_ALLCHILDREN);
        }
    }
};
