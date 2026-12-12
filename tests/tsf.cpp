// Real Windows TSF document, in this process only. Does not register the test TIP or send keys to the desktop.
#include "../native/common.h"
#include <ctffunc.h>
#include "TestThread.h"
#include <iostream>
#include <stdexcept>

static void verify(HRESULT hr, int line) {
    if (hr != S_OK) {
        std::cerr << "line " << line << ": HRESULT 0x" << std::hex << hr << std::endl;
        throw std::runtime_error("TSF error");
    }
}
#define REQUIRE(expr) verify((expr), __LINE__)

class TestMenu final : public ITfMenu {
public:
    std::vector<std::wstring> labels;
    ULONG STDMETHODCALLTYPE AddRef() override { return 2; }
    ULONG STDMETHODCALLTYPE Release() override { return 1; }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (id != IID_IUnknown && id != IID_ITfMenu) return E_NOINTERFACE;
        *out = static_cast<ITfMenu*>(this);
        AddRef(); return S_OK;
    }
    HRESULT STDMETHODCALLTYPE AddMenuItem(UINT id, DWORD flags, HBITMAP, HBITMAP,
            const WCHAR* name, ULONG size, ITfMenu**) override {
        if (flags & TF_LBMENUF_SEPARATOR) return S_OK;
        if (!id || !name) return E_INVALIDARG;
        labels.emplace_back(name, size);
        return S_OK;
    }
};

static void checkMenu(ITfLangBarItemMgr* bar) {
    ComPtr<ITfLangBarItem> item;
    REQUIRE(bar->GetItem(GUID_LBI_INPUTMODE, &item));
    TF_LANGBARITEMINFO info{};
    REQUIRE(item->GetInfo(&info));
    if (info.clsidService != serviceId || !(info.dwStyle & TF_LBI_STYLE_SHOWNINTRAY))
        throw std::runtime_error("No HamType tray button");
    ComPtr<ITfLangBarItemButton> button;
    REQUIRE(item.As(&button));
    HICON face{};
    REQUIRE(button->GetIcon(&face));
    if (!face) throw std::runtime_error("Missing hamster icon");
    DestroyIcon(face);
    TestMenu menu;
    REQUIRE(button->InitMenu(&menu));
    if (menu.labels != std::vector<std::wstring>{L"設定", L"要注意語", L"入力画面を開く"})
        throw std::runtime_error("HamType menu incomplete");
    if (button->OnMenuSelect(UINT_MAX) != E_INVALIDARG) throw std::runtime_error("Unknown menu item handled");
    std::cout << "PASS: HamType taskbar button and menu" << std::endl;
}

class ReadText final : public ITfEditSession {
    ULONG refs = 1;
    ITfContext* ctx;
public:
    explicit ReadText(ITfContext* target) : ctx(target) {}
    std::wstring result;
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (id != IID_IUnknown && id != IID_ITfEditSession) return E_NOINTERFACE;
        *out = static_cast<ITfEditSession*>(this);
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
    ULONG STDMETHODCALLTYPE Release() override { return --refs; }
    HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie ec) override {
        ComPtr<ITfRange> start, end;
        CHECK_HR(ctx->GetStart(ec, &start));
        CHECK_HR(ctx->GetEnd(ec, &end));
        CHECK_HR(start->ShiftEndToRange(ec, end.Get(), TF_ANCHOR_END));
        WCHAR buffer[512]{};
        ULONG n = 0;
        CHECK_HR(start->GetText(ec, 0, buffer, ARRAYSIZE(buffer), &n));
        result.assign(buffer, n);
        return S_OK;
    }
};

static std::wstring text(ITfContext* ctx, TfClientId id) {
    ReadText session(ctx);
    HRESULT hr;
    REQUIRE(ctx->RequestEditSession(id, &session, TF_ES_READ | TF_ES_SYNC, &hr));
    REQUIRE(hr);
    return session.result;
}

static std::string utf8(const std::wstring& value) {
    std::string s(value.size() * 4 + 1, 0);
    auto n = WideCharToMultiByte(CP_UTF8, 0, value.data(), static_cast<int>(value.size()),
        s.data(), static_cast<int>(s.size()), nullptr, nullptr);
    s.resize(n);
    return s;
}

static void expect(ITfContext* ctx, TfClientId owner, const std::wstring& target) {
    auto start = GetTickCount64();
    while (GetTickCount64() - start < 8000) {
        MSG msg{};
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        if (text(ctx, owner) == target) {
            std::cout << utf8(target) << " (" << (GetTickCount64() - start) << " ms)" << std::endl;
            return;
        }
        MsgWaitForMultipleObjects(0, nullptr, FALSE, 15, QS_ALLINPUT);
    }
    std::cerr << "expected " << utf8(target) << " got " << utf8(text(ctx,owner)) << std::endl;
    std::cerr << "test thread foreground: " << (GetForegroundWindow() == GetFocus()) << std::endl;
    throw std::runtime_error("unexpected text");
}

static void test(const wchar_t* path) {
    bool installed = wcscmp(path, L"--installed") == 0;
    ComPtr<ITfThreadMgrEx> tm;
    REQUIRE(CoCreateInstance(CLSID_TF_ThreadMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&tm)));
    TfClientId owner;
    REQUIRE(tm->ActivateEx(&owner, installed ? 0 : TF_TMAE_NOACTIVATETIP));
    ComPtr<ITfDocumentMgr> doc;
    ComPtr<ITfContext> ctx;
    TfEditCookie ec;
    REQUIRE(tm->CreateDocumentMgr(&doc));
    REQUIRE(doc->CreateContext(owner, 0, nullptr, &ctx, &ec));
    REQUIRE(doc->Push(ctx.Get()));
    REQUIRE(tm->SetFocus(doc.Get()));
    HWND window = nullptr;
    BYTE keyboard[256]{};
    if (!SetKeyboardState(keyboard)) throw std::runtime_error("No test thread keyboard state");
    TestThread host(tm.Get());
    ComPtr<ITfTextInputProcessor> tip;
    ComPtr<ITfKeystrokeMgr> keyboardManager;
    ComPtr<ITfInputProcessorProfileMgr> profiles;
    if (installed) {
        // Ask Windows to activate the installed COM class only within this test process.
        REQUIRE(CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER,
                                 IID_PPV_ARGS(&profiles)));
        window = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_TOPMOST, L"STATIC", L"HamType · TSF test",
            WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU, 200, 280, 400, 120, nullptr, nullptr, GetModuleHandle(nullptr), nullptr);
        if (!window) throw std::runtime_error("No test window");
        ComPtr<ITfDocumentMgr> previous;
        REQUIRE(tm->AssociateFocus(window, doc.Get(), &previous));
        ShowWindow(window, SW_SHOW);
        SetActiveWindow(window);
        SetForegroundWindow(window);
        SetFocus(window);
        auto deadline = GetTickCount64() + 90000;
        while (GetForegroundWindow() != window) {
            auto now = GetTickCount64();
            if (now >= deadline || !IsWindow(window)) throw std::runtime_error("Test window did not get focus");
            MsgWaitForMultipleObjects(0, nullptr, FALSE, static_cast<DWORD>(deadline - now), QS_ALLINPUT);
            MSG msg{};
            while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) DispatchMessageW(&msg);
        }
        auto drainMessages = []() {
            MSG event{};
            while (PeekMessageW(&event, nullptr, 0, 0, PM_REMOVE)) {
                TranslateMessage(&event);
                DispatchMessageW(&event);
            }
        };
        // Process focus/activation notifications before the first simulated keystroke.
        drainMessages();
        REQUIRE(profiles->ActivateProfile(TF_PROFILETYPE_INPUTPROCESSOR, japanese, serviceId, profileId,
                                          nullptr, TF_IPPMF_FORPROCESS));
        drainMessages();
        REQUIRE(tm->SetFocus(doc.Get()));
        ComPtr<ITfDocumentMgr> current;
        REQUIRE(tm->GetFocus(&current));
        if (current.Get() != doc.Get()) throw std::runtime_error("Wrong test document");
        REQUIRE(tm.As(&keyboardManager));
        TF_INPUTPROCESSORPROFILE active{};
        REQUIRE(profiles->GetActiveProfile(GUID_TFCAT_TIP_KEYBOARD, &active));
        if (active.clsid != serviceId || active.guidProfile != profileId)
            throw std::runtime_error("Windows did not activate HamType");
        CLSID foreground{};
        REQUIRE(keyboardManager->GetForeground(&foreground));
        if (foreground != serviceId) throw std::runtime_error("HamType key sink is not active");
        std::cout << "Windows selected HamType; TSF key sink active" << std::endl;
    } else {
        auto dll = LoadLibraryW(path);
        if (!dll) throw std::runtime_error("TIP DLL not found");
        using GetClass = HRESULT(WINAPI*)(REFCLSID,REFIID,void**);
        auto factoryFunc = reinterpret_cast<GetClass>(GetProcAddress(dll, "DllGetClassObject"));
        ComPtr<IClassFactory> factory;
        REQUIRE(factoryFunc(serviceId, IID_PPV_ARGS(&factory)));
        REQUIRE(factory->CreateInstance(nullptr, IID_PPV_ARGS(&tip)));
        REQUIRE(tip->Activate(&host, owner));
        if (!host.keys) throw std::runtime_error("No key sink");
    }
    ComPtr<ITfLangBarItemMgr> bar;
    REQUIRE(tm.As(&bar));
    checkMenu(bar.Get());
    auto key = [&](WPARAM code) {
        BOOL eaten = FALSE;
        LPARAM lp = 1 | (MapVirtualKeyW(static_cast<UINT>(code), MAPVK_VK_TO_VSC) << 16);
        REQUIRE(installed ? keyboardManager->TestKeyDown(code, lp, &eaten) :
                            host.keys->OnTestKeyDown(ctx.Get(), code, lp, &eaten));
        if (!eaten) { std::cerr << "test rejected " << code << std::endl; throw std::runtime_error("test key"); }
        REQUIRE(installed ? keyboardManager->KeyDown(code, lp, &eaten) :
                            host.keys->OnKeyDown(ctx.Get(), code, lp, &eaten));
        if (!eaten) { std::cerr << "key rejected " << code << std::endl; throw std::runtime_error("key"); }
    };
    auto type = [&](std::string_view keys) { for (char c : keys) key(static_cast<WPARAM>(c)); };
    if (installed && GetForegroundWindow() != window) throw std::runtime_error("Test window lost focus");
    type("HASHI");
    expect(ctx.Get(), owner, L"橋");
    type("WOTSUKATTESOBAWOTABETA");
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた");
    key(VK_RETURN);
    type("YOUCHUUIGOWOTOUROKUSURU");
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた要注意語を登録する");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた");
    type("KYOUHAIITENNKIDESU");
    key(VK_OEM_PERIOD);
    type("HASHI");
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた今日はいい天気です。橋");
    key(VK_SPACE);
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた今日はいい天気です。箸");
    key(VK_RETURN);
    type("HASHIWOTSUKATTESOBAWOTABETA");
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた今日はいい天気です。箸箸を使ってそばを食べた");
    key(VK_ESCAPE);
    type("GITHUB");
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた今日はいい天気です。箸github");
    key(VK_OEM_PERIOD);
    type("COM");
    expect(ctx.Get(), owner, L"箸を使ってそばを食べた今日はいい天気です。箸github.com");
    key(VK_RETURN);
    if (tip) {
        REQUIRE(tip->Deactivate());
        ComPtr<ITfLangBarItem> item;
        if (bar->GetItem(GUID_LBI_INPUTMODE, &item) == S_OK && item)
            throw std::runtime_error("Stale HamType tray button");
    }
    if (window) DestroyWindow(window);
    REQUIRE(doc->Pop(TF_POPF_ALL));
    REQUIRE(tm->Deactivate());
}

int wmain(int argc, wchar_t** argv) {
    // Keep the on-demand test engine in the test process's job, so it releases the build
    // directory as soon as this program exits (instead of waiting for the idle timeout).
    if (argc < 2 || wcscmp(argv[1], L"--installed") != 0) {
        HANDLE group = CreateJobObjectW(nullptr, nullptr);
        JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
        limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
        if (!group || !SetInformationJobObject(group, JobObjectExtendedLimitInformation, &limits, sizeof(limits)) ||
            !AssignProcessToJobObject(group, GetCurrentProcess())) return 3;
    }
    HRESULT hr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(hr)) return 2;
    try { test(argc > 1 ? argv[1] : L"app\\HamTypeTip.dll"); std::cout << "PASS: native TSF composition and local model" << std::endl; }
    catch (const std::exception& e) { std::cerr << e.what() << std::endl; return 1; }
    CoUninitialize();
    return 0;
}
