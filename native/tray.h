#pragma once
#include "common.h"
#include <algorithm>
#include <ctffunc.h>
#include <olectl.h>

// The profile image belongs to Windows. The input-mode button beside it is
// the one Windows actually delivers clicks to, including on a vertical taskbar.
class Tray final : public ITfLangBarItemButton, public ITfSource, private Ref {
    enum : UINT { Settings = 1, Words, Editor };
    struct Action { UINT id; const wchar_t* label; const wchar_t* argument; };
    static constexpr Action menu[] = {
        { Settings, L"設定", L"--settings" },
        { Words, L"要注意語", L"--words" },
        { 0, L"", nullptr },
        { Editor, L"入力画面を開く", L"--editor" }
    };
    ComPtr<ITfLangBarItemSink> sink;
    bool japaneseMode = true;
    bool tracking = false;

public:
    bool inMenu() const { return tracking; }
    void setMode(bool enable) {
        japaneseMode = enable;
        if (sink) sink->OnUpdate(TF_LBI_TOOLTIP);
    }

    ULONG STDMETHODCALLTYPE AddRef() override { return retain(); }
    ULONG STDMETHODCALLTYPE Release() override { return release(); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id == IID_IUnknown || id == IID_ITfLangBarItem || id == IID_ITfLangBarItemButton)
            *out = static_cast<ITfLangBarItemButton*>(this);
        else if (id == IID_ITfSource) *out = static_cast<ITfSource*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE AdviseSink(REFIID id, IUnknown* listener, DWORD* cookie) override {
        if (!listener || !cookie) return E_INVALIDARG;
        if (id != IID_ITfLangBarItemSink) return CONNECT_E_CANNOTCONNECT;
        if (sink) return CONNECT_E_ADVISELIMIT;
        CHECK_HR(listener->QueryInterface(IID_PPV_ARGS(&sink)));
        *cookie = 1;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE UnadviseSink(DWORD cookie) override {
        if (cookie != 1 || !sink) return CONNECT_E_NOCONNECTION;
        sink.Reset();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetInfo(TF_LANGBARITEMINFO* info) override {
        if (!info) return E_POINTER;
        *info = { serviceId, GUID_LBI_INPUTMODE, TF_LBI_STYLE_SHOWNINTRAY | TF_LBI_STYLE_BTN_BUTTON, 0, L"HamType" };
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetIcon(HICON* icon) override {
        if (!icon) return E_POINTER;
        *icon = static_cast<HICON>(LoadImageW(module, MAKEINTRESOURCEW(102), IMAGE_ICON,
            GetSystemMetrics(SM_CXSMICON), GetSystemMetrics(SM_CYSMICON), LR_DEFAULTCOLOR));
        return *icon ? S_OK : E_FAIL;
    }
    HRESULT STDMETHODCALLTYPE GetText(BSTR* text) override {
        if (!text) return E_POINTER;
        *text = SysAllocString(L"HamType");
        return *text ? S_OK : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE GetTooltipString(BSTR* text) override {
        if (!text) return E_POINTER;
        *text = SysAllocString(japaneseMode ? L"HamType · 日本語" : L"HamType · 英数");
        return *text ? S_OK : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE GetStatus(DWORD* status) override {
        if (!status) return E_POINTER;
        *status = 0;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Show(BOOL) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE InitMenu(ITfMenu* target) override {
        if (!target) return E_POINTER;
        for (auto& item : menu)
            CHECK_HR(target->AddMenuItem(item.id, item.id ? 0 : TF_LBMENUF_SEPARATOR, nullptr, nullptr,
                item.label, static_cast<ULONG>(wcslen(item.label)), nullptr));
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnMenuSelect(UINT id) override {
        for (auto& item : menu) {
            if (!item.id || item.id != id) continue;
            try {
                const auto folder = directory();
                const auto exe = folder + L"HamType.exe";
                std::wstring args = L"\"" + exe + L"\" " + item.argument;
                STARTUPINFOW startup{sizeof(startup)};
                PROCESS_INFORMATION process{};
                if (!CreateProcessW(exe.c_str(), args.data(), nullptr, nullptr, FALSE, 0, nullptr,
                        folder.c_str(), &startup, &process)) return HRESULT_FROM_WIN32(GetLastError());
                CloseHandle(process.hThread);
                CloseHandle(process.hProcess);
                return S_OK;
            } catch (...) { return E_OUTOFMEMORY; }
        }
        return E_INVALIDARG;
    }
    HRESULT STDMETHODCALLTYPE OnClick(TfLBIClick click, POINT pt, const RECT* area) override {
        if (click == TF_LBI_CLK_LEFT) return OnMenuSelect(Editor);
        if (click != TF_LBI_CLK_RIGHT) return E_INVALIDARG;
        // TrackPopupMenu runs a nested message loop. The TIP can deactivate in that loop.
        ComPtr<Tray> keep(this);
        HMENU popup = CreatePopupMenu();
        if (!popup) return E_FAIL;
        for (auto& item : menu) {
            if (!AppendMenuW(popup, item.id ? MF_STRING : MF_SEPARATOR, item.id, item.label)) {
                DestroyMenu(popup);
                return E_FAIL;
            }
        }
        TPMPARAMS pos{sizeof(pos)};
        if (area) pos.rcExclude = *area;
        MONITORINFO monitor{sizeof(monitor)};
        if (GetMonitorInfoW(MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST), &monitor)) {
            const auto& work = monitor.rcWork;
            pt.x = std::clamp(pt.x, work.left, work.right - 1);
            pt.y = std::clamp(pt.y, work.top, work.bottom - 1);
        }
        // Clicking the taskbar can already have removed focus from the text host.
        HWND owner = GetFocus();
        if (!owner) owner = GetActiveWindow();
        bool temporary = !owner;
        if (temporary) {
            owner = CreateWindowExW(WS_EX_TOOLWINDOW, L"STATIC", nullptr, WS_POPUP,
                pt.x, pt.y, 0, 0, nullptr, nullptr, module, nullptr);
            if (!owner) { DestroyMenu(popup); return E_FAIL; }
            SetForegroundWindow(owner);
        }
        // No WM_COMMAND is sent into the application the user is editing.
        tracking = true;
        UINT id = TrackPopupMenuEx(popup, TPM_NONOTIFY | TPM_RETURNCMD | TPM_RIGHTBUTTON,
            pt.x, pt.y, owner, area ? &pos : nullptr);
        tracking = false;
        DestroyMenu(popup);
        if (temporary) DestroyWindow(owner);
        return id ? OnMenuSelect(id) : S_OK;
    }
};
