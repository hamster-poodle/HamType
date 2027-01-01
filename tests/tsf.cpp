// Real Windows TSF document, in this process only. Does not register the test TIP or send keys to the desktop.
#include "../native/common.h"
#include "../native/candidates.h"
#include <ctffunc.h>
#include <ime.h>
#include "TestThread.h"
#include <iostream>
#include <stdexcept>

HMODULE module = GetModuleHandleW(nullptr);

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

static HWND candidateList(HWND owner) {
    HWND popup = nullptr;
    while ((popup = FindWindowExW(nullptr, popup, L"STATIC", L"HamType 変換候補")) != nullptr) {
        if (GetWindow(popup, GW_OWNER) == owner && IsWindowVisible(popup))
            return FindWindowExW(popup, nullptr, L"LISTBOX", nullptr);
    }
    return nullptr;
}

static std::string utf8(const std::wstring& value);

static void checkList(HWND owner, const wchar_t* selected, const wchar_t* other = nullptr,
                      const wchar_t* hiragana = nullptr, const wchar_t* katakana = nullptr) {
    HWND list = candidateList(owner);
    if (!selected && !list) return;
    if (!list || !selected || GetFocus() != owner) throw std::runtime_error("Wrong popup lifetime or focus");
    int count = static_cast<int>(SendMessageW(list, LB_GETCOUNT, 0, 0));
    int index = static_cast<int>(SendMessageW(list, LB_GETCURSEL, 0, 0));
    bool found = !other;
    std::wstring firstRows;
    if (index < 0 || index >= count) throw std::runtime_error("No active candidate");
    if (hiragana && (count < 2 || SendMessageW(list, LB_GETTOPINDEX, 0, 0) != 0))
        throw std::runtime_error("Kana not on the initial page");
    for (int i = 0; i < count; ++i) {
        auto length = SendMessageW(list, LB_GETTEXTLEN, i, 0);
        if (length <= 0) throw std::runtime_error("Empty candidate");
        std::wstring value(length + 1, 0);
        SendMessageW(list, LB_GETTEXT, i, reinterpret_cast<LPARAM>(value.data()));
        value.resize(length);
        if (hiragana && i < 4) {
            if (i) firstRows += L" / ";
            firstRows += value;
        }
        if (hiragana && ((i == 0) != (value == hiragana) || (i == 1) != (value == katakana)))
            throw std::runtime_error("Kana rows misplaced or duplicated");
        if (i == index && value != selected) throw std::runtime_error("Incorrect selected candidate");
        if (other && value == other) found = true;
    }
    if (!found) throw std::runtime_error("Alternative missing from list");
    if (hiragana) std::cout << "Candidate rows: " << utf8(firstRows) << "; selected: " << utf8(selected) << std::endl;
}

static void clickRow(HWND list, int index) {
    RECT row{};
    if (SendMessageW(list, LB_GETITEMRECT, index, reinterpret_cast<LPARAM>(&row)) == LB_ERR)
        throw std::runtime_error("Missing candidate row");
    SendMessageW(list, WM_LBUTTONDOWN, MK_LBUTTON, MAKELPARAM(15, (row.top + row.bottom) / 2));
}

static void checkPopup() {
    HWND host = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, L"STATIC", nullptr, WS_POPUP,
                                 0, 0, 10, 10, nullptr, nullptr, module, nullptr);
    if (!host) throw std::runtime_error("Cannot create popup owner");
    HWND focus = GetFocus();
    CandidateList menu;
    auto options = [] { return std::vector<std::wstring>{L"こう", L"コウ", L"校", L"工", L"公", L"港", L"高", L"幸", L"光"}; };
    menu.update(host, options(), 8);
    RECT area{};
    SystemParametersInfoW(SPI_GETWORKAREA, 0, &area, 0);
    RECT anchor{area.right - 30, area.bottom - 30, area.right - 10, area.bottom - 10};
    menu.position(host, anchor);
    HWND list = candidateList(host);
    RECT popup{};
    if (!list || !GetWindowRect(GetParent(list), &popup) || popup.bottom > anchor.top ||
        popup.right > area.right || GetFocus() != focus || SendMessageW(list, LB_GETCOUNT, 0, 0) != 9 ||
        SendMessageW(list, LB_GETCURSEL, 0, 0) != 8 || SendMessageW(list, LB_GETTOPINDEX, 0, 0) != 2)
        throw std::runtime_error("Last candidate off screen or popup activated");
    SendMessageW(list, WM_LBUTTONDOWN, MK_LBUTTON, MAKELPARAM(15, 15));
    if (menu.takeClick() != 2 || GetFocus() != focus) throw std::runtime_error("Wrong clicked candidate");
    menu.update(host, options(), 2);
    menu.position(host, anchor);
    if (SendMessageW(list, LB_GETTOPINDEX, 0, 0) != 0 || SendMessageW(list, LB_GETCURSEL, 0, 0) != 2)
        throw std::runtime_error("Returning to the original spelling hid the kana");
    for (int i = 0; i < 2; i++) {
        clickRow(list, i);
        if (menu.takeClick() != i || GetFocus() != focus) throw std::runtime_error("Wrong kana click");
    }
    menu.close();
    if (candidateList(host)) throw std::runtime_error("Popup left visible");
    DestroyWindow(host);
    std::cout << "PASS: candidate popup paging, click, focus and screen edges" << std::endl;
}

class TestEdit final : public ITfEditSession {
    ULONG refs = 1;
    ITfContext* ctx;
    std::wstring_view insert;
public:
    explicit TestEdit(ITfContext* target, std::wstring_view input = {}) : ctx(target), insert(input) {}
    std::wstring result, selected, marked;
    bool checkTarget = false;
    ITfCompartment* closeDuringRead = nullptr;
    TfClientId owner = TF_CLIENTID_NULL;
    bool beforeInsertedText = false;
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (id != IID_IUnknown && id != IID_ITfEditSession) return E_NOINTERFACE;
        *out = static_cast<ITfEditSession*>(this);
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return ++refs; }
    ULONG STDMETHODCALLTYPE Release() override { return --refs; }
    HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie ec) override {
        if (closeDuringRead) {
            VARIANT mode{};
            mode.vt = VT_I4;
            mode.lVal = 0;
            return closeDuringRead->SetValue(owner, &mode);
        }
        if (!insert.empty()) {
            ComPtr<ITfInsertAtSelection> writer;
            ComPtr<ITfRange> range;
            CHECK_HR(ctx->QueryInterface(IID_PPV_ARGS(&writer)));
            CHECK_HR(writer->InsertTextAtSelection(ec, 0, insert.data(), static_cast<LONG>(insert.size()), &range));
            CHECK_HR(range->Collapse(ec, beforeInsertedText ? TF_ANCHOR_START : TF_ANCHOR_END));
            TF_SELECTION caret{range.Get(), {TF_AE_NONE, FALSE}};
            return ctx->SetSelection(ec, 1, &caret);
        }
        ComPtr<ITfRange> start, end;
        CHECK_HR(ctx->GetStart(ec, &start));
        CHECK_HR(ctx->GetEnd(ec, &end));
        CHECK_HR(start->ShiftEndToRange(ec, end.Get(), TF_ANCHOR_END));
        WCHAR buffer[512]{};
        ULONG n = 0;
        CHECK_HR(start->GetText(ec, 0, buffer, ARRAYSIZE(buffer), &n));
        result.assign(buffer, n);
        if (!checkTarget) return S_OK;
        TF_SELECTION selection{};
        CHECK_HR(ctx->GetSelection(ec, TF_DEFAULT_SELECTION, 1, &selection, &n));
        if (n != 1) return E_FAIL;
        ComPtr<ITfRange> range;
        range.Attach(selection.range);
        CHECK_HR(range->GetText(ec, 0, buffer, ARRAYSIZE(buffer), &n));
        selected.assign(buffer, n);
        ComPtr<ITfProperty> property;
        ComPtr<IEnumTfRanges> spans;
        ComPtr<ITfCategoryMgr> categories;
        CHECK_HR(ctx->GetProperty(GUID_PROP_ATTRIBUTE, &property));
        CHECK_HR(property->EnumRanges(ec, &spans, start.Get()));
        CHECK_HR(CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&categories)));
        ComPtr<ITfRange> span;
        while (spans->Next(1, &span, &n) == S_OK) {
            VARIANT value{};
            GUID id{};
            if (property->GetValue(ec, span.Get(), &value) == S_OK && value.vt == VT_I4)
                categories->GetGUID(value.lVal, &id);
            VariantClear(&value);
            if (id != targetId) continue;
            CHECK_HR(span->GetText(ec, 0, buffer, ARRAYSIZE(buffer), &n));
            marked.append(buffer, n);
        }
        return S_OK;
    }
};

static std::wstring text(ITfContext* ctx, TfClientId id) {
    TestEdit session(ctx);
    HRESULT hr;
    REQUIRE(ctx->RequestEditSession(id, &session, TF_ES_READ | TF_ES_SYNC, &hr));
    REQUIRE(hr);
    return session.result;
}

static void expectCommitted(ITfContext* ctx) {
    ComPtr<ITfContextComposition> owner;
    ComPtr<IEnumITfCompositionView> items;
    ComPtr<ITfCompositionView> item;
    REQUIRE(ctx->QueryInterface(IID_PPV_ARGS(&owner)));
    REQUIRE(owner->EnumCompositions(&items));
    ULONG count = 0;
    if (items->Next(1, &item, &count) != S_FALSE || count != 0)
        throw std::runtime_error("Composition still active");
}

static std::string utf8(const std::wstring& value) {
    std::string s(value.size() * 4 + 1, 0);
    auto n = WideCharToMultiByte(CP_UTF8, 0, value.data(), static_cast<int>(value.size()),
        s.data(), static_cast<int>(s.size()), nullptr, nullptr);
    s.resize(n);
    return s;
}

// A newly published generation starts its own broker. The keys must be
// delivered immediately, including when loading that process takes seconds.
constexpr DWORD coldStart = 120000;

template<class Check>
static bool pumpUntil(Check check, DWORD timeout) {
    auto deadline = GetTickCount64() + timeout;
    do {
        MSG msg{};
        while (PeekMessageW(&msg, nullptr, 0, 0, PM_REMOVE)) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
        if (check()) return true;
        MsgWaitForMultipleObjects(0, nullptr, FALSE, 15, QS_ALLINPUT);
    } while (GetTickCount64() < deadline);
    return false;
}

static void expect(ITfContext* ctx, TfClientId owner, const std::wstring& target, DWORD timeout = 8000) {
    auto start = GetTickCount64();
    if (pumpUntil([&] { return text(ctx, owner) == target; }, timeout)) {
        std::cout << utf8(target) << " (" << (GetTickCount64() - start) << " ms)" << std::endl;
        return;
    }
    std::cerr << "expected " << utf8(target) << " got " << utf8(text(ctx,owner)) << std::endl;
    std::cerr << "test thread foreground: " << (GetForegroundWindow() == GetFocus()) << std::endl;
    throw std::runtime_error("unexpected text");
}

static void test(const wchar_t* path, bool update) {
    bool installed = wcscmp(path, L"--installed") == 0;
    if (!installed) checkPopup();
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
    TestThread host(tm.Get());
    ComPtr<ITfTextInputProcessor> tip;
    ComPtr<ITfKeystrokeMgr> keyboardManager;
    ComPtr<ITfInputProcessorProfileMgr> profiles;
    if (installed) {
        // Ask Windows to activate the installed COM class only within this test process.
        REQUIRE(CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER,
                                 IID_PPV_ARGS(&profiles)));
        // The shell can deny foreground activation to a background build.
        // Keep the installed-test window selectable in the task switcher.
        window = CreateWindowExW(WS_EX_APPWINDOW | WS_EX_TOPMOST, L"STATIC", L"HamType · TSF test",
            WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU, 200, 280, 400, 120, nullptr, nullptr, GetModuleHandle(nullptr), nullptr);
        if (!window) throw std::runtime_error("No test window");
        ComPtr<ITfDocumentMgr> previous;
        REQUIRE(tm->AssociateFocus(window, doc.Get(), &previous));
        ShowWindow(window, SW_SHOW);
        SetActiveWindow(window);
        SetForegroundWindow(window);
        // A background launch can become foreground without keyboard focus.
        // TSF needs both the focused HWND and its associated document.
        auto focusWindow = [&]() {
            if (!IsWindow(window)) throw std::runtime_error("Test window closed");
            if (GetForegroundWindow() != window) return false;
            if (GetFocus() != window) SetFocus(window);
            return GetFocus() == window;
        };
        if (!pumpUntil(focusWindow, 90000)) throw std::runtime_error("Test window did not get focus");
        REQUIRE(profiles->ActivateProfile(TF_PROFILETYPE_INPUTPROCESSOR, japanese, serviceId, profileId,
                                          nullptr, TF_IPPMF_FORPROCESS));
        if (!pumpUntil(focusWindow, 90000)) throw std::runtime_error("Test profile did not get focus");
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
        // The synthetic document has no layout; give its window a real system caret.
        if (!CreateCaret(window, nullptr, 2, 22) || !SetCaretPos(30, 20))
            throw std::runtime_error("Missing test caret");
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
    ComPtr<ITfDisplayAttributeInfo> info;
    if (installed) {
        ComPtr<ITfDisplayAttributeMgr> styles;
        REQUIRE(CoCreateInstance(CLSID_TF_DisplayAttributeMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&styles)));
        CLSID provider{};
        REQUIRE(styles->GetDisplayAttributeInfo(targetId, &info, &provider));
        if (!info || provider != serviceId) throw std::runtime_error("No registered HamType attribute");
    } else {
        ComPtr<ITfDisplayAttributeProvider> provider;
        REQUIRE(tip.As(&provider));
        REQUIRE(provider->GetDisplayAttributeInfo(targetId, &info));
    }
    TF_DISPLAYATTRIBUTE attr{};
    REQUIRE(info->GetAttributeInfo(&attr));
    if (!attr.fBoldLine || attr.bAttr != TF_ATTR_TARGET_CONVERTED) throw std::runtime_error("Missing highlight");
    auto setModifiers = [&] {
        // Read any pending keyboard-state update before staging the synthetic
        // key. TSF may pump messages between probing and delivering the key.
        BYTE previous[256];
        if (!GetKeyboardState(previous) || !SetKeyboardState(keyboard))
            throw std::runtime_error("No test thread keyboard state");
    };
    auto accepts = [&](WPARAM code, LPARAM lp) {
        setModifiers();
        BOOL eaten = FALSE;
        REQUIRE(installed ? keyboardManager->TestKeyDown(code, lp, &eaten) :
                            host.keys->OnTestKeyDown(ctx.Get(), code, lp, &eaten));
        return eaten != FALSE;
    };
    auto key = [&](WPARAM code, LPARAM extra = 0, bool handled = true) {
        BOOL eaten = FALSE;
        LPARAM lp = 1 | extra;
        if (!(extra & 0xff0000)) lp |= MapVirtualKeyW(static_cast<UINT>(code), MAPVK_VK_TO_VSC) << 16;
        if (!accepts(code, lp)) {
            std::cerr << "test rejected " << code << std::endl;
            if (installed) {
                ComPtr<ITfDocumentMgr> current;
                CLSID foreground{};
                std::cerr << "window active=" << (GetForegroundWindow() == window)
                          << " focused=" << (GetFocus() == window)
                          << " document=" << (tm->GetFocus(&current) == S_OK && current.Get() == doc.Get())
                          << " sink=" << (keyboardManager->GetForeground(&foreground) == S_OK && foreground == serviceId)
                          << std::endl;
            }
            throw std::runtime_error("test key");
        }
        setModifiers();
        REQUIRE(installed ? keyboardManager->KeyDown(code, lp, &eaten) :
                            host.keys->OnKeyDown(ctx.Get(), code, lp, &eaten));
        if ((eaten != FALSE) != handled) {
            std::cerr << "unexpected handling of key " << code << " (expected " << handled
                      << ", shift " << (GetKeyState(VK_SHIFT) < 0) << ", ctrl " << (GetKeyState(VK_CONTROL) < 0)
                      << ", alt " << (GetKeyState(VK_MENU) < 0)
                      << ", win " << (GetKeyState(VK_LWIN) < 0 || GetKeyState(VK_RWIN) < 0) << ')' << std::endl;
            throw std::runtime_error("key");
        }
    };
    auto type = [&](std::string_view keys) { for (char c : keys) key(static_cast<WPARAM>(c)); };
    if (installed && (GetForegroundWindow() != window || GetFocus() != window))
        throw std::runtime_error("Test window lost focus");
    key(VK_IME_ON);
    if (update) {
        auto publish = [](const char* phase) {
            std::cout << "update:" << phase << std::endl;
            std::string name;
            if (!std::getline(std::cin, name) || name.empty()) throw std::runtime_error("No update");
            return name;
        };
        auto sink = host.keys.Get();
        type("AOI");
        key(VK_SPACE);
        expect(ctx.Get(), owner, L"葵", coldStart);
        auto next = publish("composing");
        key(VK_DOWN);
        expect(ctx.Get(), owner, L"青井");
        key(VK_RETURN);
        if (GetModuleHandleA(next.c_str())) throw std::runtime_error("Replaced an active composition");
        // No message pump between these keys: the new broker may still be
        // starting. Escape cancels only the next word, not the Enter before it.
        type("DESU");
        key(VK_RETURN);
        type("K");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, L"青井です", coldStart);
        expectCommitted(ctx.Get());
        if (!GetModuleHandleA(next.c_str())) throw std::runtime_error("Did not switch on next input");
        key(VK_IME_OFF);
        expectCommitted(ctx.Get());
        auto previous = next;
        next = publish("english");
        if (accepts('A', 1) || !GetModuleHandleA(next.c_str())) throw std::runtime_error("Lost English mode");
        if (GetModuleHandleA(previous.c_str())) throw std::runtime_error("Retired input still mapped");
        key(VK_IME_ON);
        checkMenu(bar.Get());
        auto missing = publish("invalid");
        // The period is a sentence boundary even before the new broker has
        // decoded it. The next word's Down must not escape to the application.
        type("TSU");
        key(VK_OEM_PERIOD);
        type("AOI");
        key(VK_DOWN);
        expect(ctx.Get(), owner, L"青井ですつ。青井", coldStart); // learned before changing generations
        key(VK_DOWN);
        expect(ctx.Get(), owner, L"青井ですつ。葵");
        key(VK_RETURN);
        if (GetModuleHandleA(missing.c_str()) || !GetModuleHandleA(next.c_str()) || host.keys.Get() != sink)
            throw std::runtime_error("Lost key subscription on failed update");
        REQUIRE(tip->Deactivate());
        REQUIRE(doc->Pop(TF_POPF_ALL));
        REQUIRE(tm->Deactivate());
        return;
    }
    // No wait for the broker, automatic conversion, or initial list before ↓.
    if (accepts(VK_LEFT, 1) || accepts(VK_RIGHT, 1) || accepts(VK_UP, 1) || accepts(VK_DOWN, 1))
        throw std::runtime_error("Captured idle arrows");
    type("AOI");
    key(VK_LEFT);
    key(VK_DOWN);
    expect(ctx.Get(), owner, L"葵", coldStart);
    if (window) checkList(window, L"葵", L"青い");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    type("AOI");
    key(VK_SPACE);
    key(VK_DOWN);
    expect(ctx.Get(), owner, L"青井");
    if (window) checkList(window, L"青井", L"葵");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    for (int arrow : {VK_UP, VK_DOWN}) {
        type("AOI");
        key(arrow);
        auto selected = arrow == VK_UP ? L"アオイ" : L"葵";
        expect(ctx.Get(), owner, selected);
        if (window) checkList(window, selected, L"青い");
        key(VK_ESCAPE);
        expectCommitted(ctx.Get());
    }
    if (window) checkList(window, nullptr);
    std::cout << "PASS: immediate Space and arrow, cancellation closes candidates" << std::endl;
    type("TSU");
    expect(ctx.Get(), owner, L"つ");
    key(VK_BACK);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    type("KYOUHATENNKI");
    expect(ctx.Get(), owner, L"今日は天気");
    key(VK_BACK);
    expect(ctx.Get(), owner, L"今日はてん");
    type("SHI");
    expect(ctx.Get(), owner, L"今日は天使");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: Backspace reopens the final reading for correction" << std::endl;
    type("TANNI");
    expect(ctx.Get(), owner, L"単位");
    key(VK_SPACE);
    expect(ctx.Get(), owner, L"単に");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    type("TANNIWOTORU");
    expect(ctx.Get(), owner, L"単位を取る");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    type("TANNISETSUMEISURU");
    expect(ctx.Get(), owner, L"単に説明する");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    std::cout << "PASS: TANNI manual and contextual choices" << std::endl;
    type("AOI");
    expect(ctx.Get(), owner, L"青い");
    if (window) checkList(window, nullptr);
    key(VK_SPACE);
    expect(ctx.Get(), owner, L"葵");
    if (window) checkList(window, L"葵", L"青井", L"あおい", L"アオイ");
    key(VK_RIGHT);
    expect(ctx.Get(), owner, L"葵");
    key(VK_UP);
    expect(ctx.Get(), owner, L"青い");
    key(VK_UP);
    expect(ctx.Get(), owner, L"アオイ");
    key(VK_UP);
    expect(ctx.Get(), owner, L"あおい");
    key(VK_LEFT);
    expect(ctx.Get(), owner, L"あおい");
    key(VK_DOWN);
    key(VK_DOWN);
    key(VK_DOWN);
    expect(ctx.Get(), owner, L"葵");
    type("DESU");
    expect(ctx.Get(), owner, L"葵です");
    if (window) checkList(window, nullptr);
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: Windows dictionary alternatives for unregistered readings" << std::endl;
    auto clause = [&](const wchar_t* value, const wchar_t* selected, const wchar_t* alternate = nullptr) {
        // A key can be accepted before a new selection has reached the
        // document. Text alone cannot distinguish two different clauses.
        TestEdit read(ctx.Get());
        read.checkTarget = true;
        auto matches = [&] {
            read.marked.clear();
            HRESULT hr;
            REQUIRE(ctx->RequestEditSession(owner, &read, TF_ES_READ | TF_ES_SYNC, &hr));
            REQUIRE(hr);
            return (read.result == value || (alternate && read.result == alternate)) &&
                read.selected == selected && read.marked == selected &&
                (!window || !*selected || candidateList(window));
        };
        if (*selected ? !pumpUntil(matches, 8000) : !matches()) {
            std::cerr << "expected " << utf8(value) << " [" << utf8(selected) << "], got "
                      << utf8(read.result) << " selected [" << utf8(read.selected)
                      << "] highlighted [" << utf8(read.marked) << "]" << std::endl;
            throw std::runtime_error("Wrong conversion target or text");
        }
        return read.result;
    };
    type("HANNEI");
    expect(ctx.Get(), owner, L"反映");
    clause(L"反映", L"");
    if (window) checkList(window, nullptr);
    key(VK_SPACE);
    clause(L"繁栄", L"繁栄");
    if (window) checkList(window, L"繁栄", L"反映");
    type("WONEGAU");
    expect(ctx.Get(), owner, L"繁栄を願う");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    type("HANNEI");
    key(VK_RIGHT);
    clause(L"反映", L"反映");
    if (window) checkList(window, L"反映", L"はんねい");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    type("HANNEISURUTO");
    expect(ctx.Get(), owner, L"反映すると");
    key(VK_RIGHT);
    clause(L"反映すると", L"反映");
    if (window) checkList(window, L"反映", L"繁栄");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF HANNEI whole-word selection, one Space for 繁栄 and continuation" << std::endl;
    type("IPPANNYU");
    key(VK_OEM_MINUS);
    type("ZA");
    key(VK_OEM_MINUS);
    expect(ctx.Get(), owner, L"一般ユーザー");
    key(VK_LEFT);
    clause(L"一般ユーザー", L"ユーザー");
    key(VK_ESCAPE);
    type("GAMENNYA");
    expect(ctx.Get(), owner, L"画面や");
    key(VK_ESCAPE);
    type("FUTANNYA");
    expect(ctx.Get(), owner, L"負担や");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: TSF nn before yu and ya" << std::endl;
    auto shifted = [&](WPARAM vk) {
        keyboard[VK_SHIFT] = 0x80;
        key(vk);
        keyboard[VK_SHIFT] = 0;
    };
    type("ASHITAKYOU");
    expect(ctx.Get(), owner, L"明日今日");
    type("YORIMOSUKININARERU");
    const auto dates = L"明日今日よりも好きになれる";
    expect(ctx.Get(), owner, dates);
    key(VK_RIGHT);
    clause(dates, L"明日");
    key(VK_RIGHT);
    clause(dates, L"今日");
    shifted(VK_LEFT);
    clause(dates, L"明日今日");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF consecutive days convert directly and remain independently selectable" << std::endl;
    for (int arrow : {VK_LEFT, VK_RIGHT}) {
        type("HANNEI");
        expect(ctx.Get(), owner, L"反映");
        shifted(arrow);
        clause(L"反映", L"反映");
        key(VK_SPACE);
        clause(L"繁栄", L"繁栄");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, L"");
        expectCommitted(ctx.Get());
    }
    type("TOUKYOUDAIGAKUNYUUGAKU");
    keyboard[VK_SHIFT] = 0x80;
    for (int modifier : {VK_SHIFT, VK_LSHIFT, VK_RSHIFT})
        if (accepts(modifier, 1)) throw std::runtime_error("Shift alone must not end composition");
    key(VK_RIGHT);
    // The preview can change before the selection arrives. Freeze the spelling
    // from the first selected frame for both subsequent Shift+arrow checks.
    auto three = clause(L"東京大学入学", L"東京大学", L"東京大学入學");
    key(VK_RIGHT);
    clause(three.c_str(), three.c_str());
    key(VK_LEFT);
    clause(three.c_str(), L"東京大学");
    keyboard[VK_SHIFT] = 0;
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: TSF Shift+arrows keep one clause editable and extend to three without committing" << std::endl;
    type("TOUKYOUDAIGAKU");
    key(VK_F6);
    shifted(VK_LEFT);
    clause(L"とうきょうだいがく", L"とうきょうだいがく");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    type("TOUKYOUDAIGAKU");
    key(VK_RIGHT);
    clause(L"東京大学", L"東京");
    shifted(VK_RIGHT);
    clause(L"東京大学", L"東京大学");
    if (window) checkList(window, L"東京大学", L"東京大學", L"とうきょうだいがく", L"トウキョウダイガク");
    shifted(VK_LEFT);
    clause(L"東京大学", L"東京");
    key(VK_RIGHT);
    clause(L"東京大学", L"大学");
    shifted(VK_LEFT);
    clause(L"東京大学", L"東京大学");
    shifted(VK_RIGHT);
    clause(L"東京大学", L"大学");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    type("TOUKYOUDAIGAKU");
    shifted(VK_RIGHT);
    clause(L"東京大学", L"東京大学");
    if (window) {
        checkList(window, L"東京大学", L"東京大學", L"とうきょうだいがく", L"トウキョウダイガク");
        clickRow(candidateList(window), 1);
    } else key(VK_UP);
    clause(L"トウキョウダイガク", L"トウキョウダイガク");
    if (window) checkList(window, L"トウキョウダイガク", L"東京大学");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF Shift+arrows join and shrink 東京大学, highlight and convert the full range" << std::endl;
    type("3KARAHAJIMARU");
    key(VK_RIGHT);
    clause(L"3から始まる", L"3");
    if (window) checkList(window, L"3", L"さん", L"さん", L"サン");
    key(VK_SPACE);
    clause(L"さんから始まる", L"さん");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF Right selects the leading 3 and Space changes only that digit to さん" << std::endl;
    for (bool digit : {false, true}) {
        type(digit ? "KAKU2" : "KAKUNI");
        auto text = digit ? L"書く2" : L"核に";
        auto head = digit ? L"書く" : L"核";
        key(VK_RIGHT);
        clause(text, head);
        if (window) checkList(window, head, L"角");
        shifted(VK_RIGHT);
        clause(text, text);
        if (window) checkList(window, text, L"角煮", L"かくに", L"カクニ");
        shifted(VK_LEFT);
        clause(text, head);
        shifted(VK_RIGHT);
        key(VK_SPACE);
        clause(L"角煮", L"角煮");
        if (window) checkList(window, L"角煮", text);
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, L"");
        expectCommitted(ctx.Get());
    }
    std::cout << "PASS: TSF Shift+arrows include に and 2 in the open candidate list; one Space selects 角煮" << std::endl;
    // Windows candidates can already be used while the scoring model is
    // still loading. This is the first result that requires that model.
    type("SHINDOMODERU");
    expect(ctx.Get(), owner, L"深度モデル", coldStart);
    if (window) checkList(window, nullptr);
    key(VK_SPACE);
    clause(L"深度モデル", L"深度");
    if (window) checkList(window, L"深度", L"震度", L"しんど", L"シンド");
    key(VK_UP);
    clause(L"シンドモデル", L"シンド");
    key(VK_UP);
    clause(L"しんどモデル", L"しんど");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF unregistered context choice before Space and full alternatives" << std::endl;
    type("TENBUNOSAI");
    expect(ctx.Get(), owner, L"天賦の才");
    key(VK_RIGHT);
    clause(L"天賦の才", L"天賦");
    if (window) checkList(window, L"天賦", L"天武", L"てんぶ", L"テンブ");
    key(VK_RIGHT);
    clause(L"天賦の才", L"才");
    if (window) checkList(window, L"才", L"際", L"さい", L"サイ");
    key(VK_UP);
    clause(L"天賦のサイ", L"サイ");
    key(VK_DOWN);
    clause(L"天賦の才", L"才");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    type("TENPUNOSAIWOMOTSU");
    expect(ctx.Get(), owner, L"天賦の才を持つ");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: TENBUNOSAI whole-word selection and TENPUNOSAI continuation" << std::endl;
    const auto original = L"青井さんと連絡しよう", corrected = L"葵さんと連絡しよう";
    for (int arrow : {VK_UP, VK_DOWN}) {
        type("AOISANTORENRAKUSHIYOU");
        key(arrow);
        clause(original, L"青井");
        if (window) checkList(window, L"青井", L"葵");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, L"");
    }
    type("AOISANTORENRAKUSHIYOU");
    expect(ctx.Get(), owner, original);
    key(VK_LEFT);
    clause(original, L"しよう");
    if (window) checkList(window, L"しよう", L"仕様", L"しよう", L"シヨウ");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    type("AOISANTORENRAKUSHIYOU");
    expect(ctx.Get(), owner, original);
    key(VK_RIGHT);
    clause(original, L"青井");
    if (window) checkList(window, L"青井", L"葵", L"あおい", L"アオイ");
    key(VK_DOWN);
    clause(corrected, L"葵");
    if (window) checkList(window, L"葵", L"青井");
    key(VK_UP);
    clause(original, L"青井");
    key(VK_LEFT);
    clause(original, L"しよう");
    if (window) checkList(window, L"しよう", L"仕様");
    key(VK_LEFT);
    clause(original, L"連絡");
    if (window) checkList(window, L"連絡", L"れんらく");
    key(VK_RIGHT);
    key(VK_TAB);
    clause(original, L"青井");
    key(VK_SPACE);
    clause(corrected, L"葵");
    key(VK_RIGHT);
    clause(corrected, L"連絡");
    key(VK_RIGHT);
    key(VK_SPACE);
    clause(L"葵さんと連絡シヨウ", L"シヨウ");
    key(VK_SPACE);
    clause(L"葵さんと連絡仕様", L"仕様");
    keyboard[VK_SHIFT] = 0x80;
    key(VK_SPACE);
    key(VK_SPACE);
    key(VK_TAB);
    keyboard[VK_SHIFT] = 0;
    clause(corrected, L"連絡");
    key(VK_LEFT);
    type("NE");
    expect(ctx.Get(), owner, L"葵さんと連絡しようね");
    clause(L"葵さんと連絡しようね", L"");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: TSF direct arrows, clause selection, wrap, independent corrections and resume" << std::endl;
    auto checkBrackets = [&](const wchar_t* plain, const wchar_t* quote, const wchar_t* black) {
        expect(ctx.Get(), owner, plain);
        key(VK_SPACE);
        clause(quote, quote);
        if (window) checkList(window, quote, black);
        key(VK_SPACE);
        clause(black, black);
        key(VK_ESCAPE);
        expectCommitted(ctx.Get());
    };
    // type("[]") would send VK_LWIN and VK_APPS instead of the bracket keys.
    key(VK_OEM_4);
    checkBrackets(L"「", L"『", L"【");
    key(VK_OEM_6);
    checkBrackets(L"」", L"』", L"】");
    key(VK_OEM_4);
    key(VK_OEM_6);
    checkBrackets(L"「」", L"『』", L"【】");
    key(VK_OEM_4);
    key('4');
    key(VK_OEM_PERIOD);
    key('5');
    key(VK_OEM_6);
    key(VK_SPACE);
    clause(L"『4.5』", L"』");
    key(VK_SPACE);
    clause(L"【4.5】", L"】");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    type("TOUKYOU");
    key(VK_OEM_4);
    key(VK_OEM_6);
    key(VK_SPACE);
    clause(L"東京『』", L"『』");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF bracket keys, single and paired choices, pair selected after a word" << std::endl;
    shifted('1');
    expect(ctx.Get(), owner, L"！");
    key(VK_SPACE);
    clause(L"❗", L"❗");
    if (window) checkList(window, L"❗", L"！");
    key(VK_DOWN);
    key(VK_DOWN);
    clause(L"‼️", L"‼️");
    key(VK_BACK);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    std::cout << "PASS: TSF Shift+1, red exclamation, emoji selection and Backspace" << std::endl;
    for (wchar_t mark : std::wstring_view(L"！。？、")) {
        type("SHASHINWOMITA");
        switch (mark) {
            case L'！': shifted('1'); break;
            case L'。': key(VK_OEM_PERIOD); break;
            case L'？': shifted(VK_OEM_2); break;
            case L'、': key(VK_OEM_COMMA); break;
        }
        auto kanji = std::wstring(L"写真を見た") + mark;
        auto kana = std::wstring(L"写真をみた") + mark;
        if (mark == L'！' && !pumpUntil([&] {
            auto shown = text(ctx.Get(), owner);
            return shown == kanji || (installed && shown == kana);
        }, 8000)) throw std::runtime_error("Missing sentence before Left");
        key(VK_LEFT);
        if (installed) {
            // A personal dictionary can already select みた after scoring.
            if (!pumpUntil([&] { return candidateList(window); }, 8000))
                throw std::runtime_error("Missing candidates after punctuation");
            if (text(ctx.Get(), owner) == kana) {
                clause(kana.c_str(), L"みた");
                checkList(window, L"みた", L"見た", L"みた", L"ミタ");
                key(VK_DOWN);
                key(VK_DOWN);
            }
        }
        clause(kanji.c_str(), L"見た");
        if (window) checkList(window, L"見た", L"みた", L"みた", L"ミタ");
        key(VK_UP);
        key(VK_UP);
        clause(kana.c_str(), L"みた");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, L"");
        expectCommitted(ctx.Get());
    }
    std::cout << "PASS: TSF edit the last word after ! . ? and comma, preserve punctuation and cancel" << std::endl;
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
    std::wstring before = L"箸を使ってそばを食べた今日はいい天気です。箸github.com";
    expect(ctx.Get(), owner, before);
    key(VK_DOWN, 0, false);
    expectCommitted(ctx.Get());
    if (!installed) { // Only the isolated dictionary guarantees this fixed form.
        type("YOUCHUUIGO");
        before += L"要注意語";
        expect(ctx.Get(), owner, before);
        key(VK_UP, 0, false);
        expectCommitted(ctx.Get());
    }
    expect(ctx.Get(), owner, before);
    keyboard[VK_SHIFT] = 0x80;
    type("AI");
    keyboard[VK_SHIFT] = 0;
    expect(ctx.Get(), owner, before + L"AI");
    key(VK_RETURN);
    before += L"AI";
    type("AI");
    expect(ctx.Get(), owner, before + L"愛");
    type("SHITERU");
    expect(ctx.Get(), owner, before + L"愛してる");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, before);
    expectCommitted(ctx.Get());
    keyboard[VK_SHIFT] = 0x80;
    type("AI");
    keyboard[VK_SHIFT] = 0;
    type("WOTSUKAU");
    expect(ctx.Get(), owner, before + L"AIを使う");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, before);
    std::cout << "PASS: TSF held Shift preserves AI, releasing Shift resumes Japanese" << std::endl;
    auto english = [&]() {
        expectCommitted(ctx.Get());
        if (window) checkList(window, nullptr);
        const int direct[] = {'A', '1', VK_SPACE, VK_OEM_PERIOD, VK_BACK, VK_RETURN, VK_ESCAPE, VK_LEFT, VK_RIGHT, VK_UP, VK_DOWN};
        for (int vk : direct)
            if (accepts(vk, 1)) throw std::runtime_error("Intercepted English input");
    };
    // No message pump between compositions. A busy broker can still have
    // the decimal or the final syllable in flight when the mode changes.
    for (int i = 0; i < 4; ++i) {
        key(VK_OEM_4);
        key('4');
        key(VK_OEM_PERIOD);
        key('5');
        key(VK_OEM_6);
        type("TSU");
        key(VK_IME_OFF);
        english();
        before += L"「4.5」つ";
        if (text(ctx.Get(), owner) != before) throw std::runtime_error("Raw keys committed at IME-off");
        key(VK_IME_ON);
    }
    std::cout << "PASS: immediate IME-off after a decimal and a syllable" << std::endl;
    type("HASHI");
    expect(ctx.Get(), owner, before + L"橋");
    key(VK_SPACE);
    key(VK_DBE_SBCSCHAR);
    key(VK_DBE_SBCSCHAR, 1L << 30); // holding the key must not toggle back
    english();
    expect(ctx.Get(), owner, before + L"箸");
    TestEdit write(ctx.Get(), L"Hello World! 2.0");
    HRESULT written;
    REQUIRE(ctx->RequestEditSession(owner, &write, TF_ES_READWRITE | TF_ES_SYNC, &written));
    REQUIRE(written);
    key(VK_DBE_DBCSCHAR);
    type("TSU");
    const auto mixed = before + L"箸Hello World! 2.0つ";
    expect(ctx.Get(), owner, mixed);
    key(VK_NONCONVERT);
    english();
    key(VK_CONVERT);
    type("N");
    key(VK_IME_OFF);
    english();
    expect(ctx.Get(), owner, mixed + L"ん");
    key(VK_IME_ON);
    keyboard[VK_MENU] = 0x80;
    key(VK_OEM_3, (1L << 29) | (0x29 << 16));
    keyboard[VK_MENU] = 0;
    english();
    key(VK_DBE_HIRAGANA);
    type("TSU");
    // An app can close the IME via TSF without delivering a toggle key.
    ComPtr<ITfCompartmentMgr> scopes;
    ComPtr<ITfCompartment> state;
    REQUIRE(tm.As(&scopes));
    REQUIRE(scopes->GetCompartment(GUID_COMPARTMENT_KEYBOARD_OPENCLOSE, &state));
    VARIANT mode{};
    mode.vt = VT_I4;
    mode.lVal = 0;
    REQUIRE(state->SetValue(owner, &mode));
    english();
    mode.lVal = 1;
    REQUIRE(state->SetValue(owner, &mode));
    type("TSU");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, mixed + L"んつ");
    std::cout << "PASS: Japanese commit, English passthrough, resume and external IME switch" << std::endl;

    // Reproduce a desktop layout switch in the middle of a document. No
    // repositioning is allowed between the English edit and the next Japanese key.
    const auto start = text(ctx.Get(), owner);
    TestEdit suffix(ctx.Get(), L"後");
    suffix.beforeInsertedText = true;
    REQUIRE(ctx->RequestEditSession(owner, &suffix, TF_ES_READWRITE | TF_ES_SYNC, &written));
    REQUIRE(written);
    type("HASHI");
    key(VK_SPACE);
    expect(ctx.Get(), owner, start + L"箸後");
    TestEdit close(ctx.Get());
    close.closeDuringRead = state.Get();
    close.owner = owner;
    REQUIRE(ctx->RequestEditSession(owner, &close, TF_ES_READ | TF_ES_SYNC, &written));
    REQUIRE(written);
    expect(ctx.Get(), owner, start + L"箸後");
    english();
    TestEdit word(ctx.Get(), L"hello world");
    REQUIRE(ctx->RequestEditSession(owner, &word, TF_ES_READWRITE | TF_ES_SYNC, &written));
    REQUIRE(written);
    REQUIRE(state->SetValue(owner, &mode));
    type("DESU");
    key(VK_RETURN);
    expect(ctx.Get(), owner, start + L"箸hello worldです後");
    expectCommitted(ctx.Get());
    if (accepts(VK_UP, 1) || accepts(VK_DOWN, 1)) throw std::runtime_error("Captured arrows after Enter");
    std::cout << "PASS: external switch while locked, mixed input before existing suffix" << std::endl;
    const auto prefix = start + L"箸hello worldです";
    type("AOISANTORENRAKUSHIYOU");
    key(VK_SPACE);
    if (!installed) key(VK_SPACE);
    const auto accepted = installed ? original : corrected;
    clause((prefix + accepted + L"後").c_str(), installed ? L"青井" : L"葵");
    key(VK_IME_OFF);
    english();
    clause((prefix + accepted + L"後").c_str(), L"");
    TestEdit after(ctx.Get(), L"!");
    REQUIRE(ctx->RequestEditSession(owner, &after, TF_ES_READWRITE | TF_ES_SYNC, &written));
    REQUIRE(written);
    expect(ctx.Get(), owner, prefix + accepted + L"!後");
    // Wait for actual kanji (kana could be rendered before the worker runs)
    // before the test job tears down the broker and the parent checks the file.
    key(VK_IME_ON);
    type("TOUKYOU");
    expect(ctx.Get(), owner, prefix + accepted + L"!東京後");
    key(VK_ESCAPE);
    std::cout << "PASS: IME off restores caret after the sentence, not the selected name" << std::endl;
    type("1");
    key(VK_RIGHT, 0, false);
    expectCommitted(ctx.Get());
    type("23");
    key(VK_UP, 0, false);
    expectCommitted(ctx.Get());
    auto lead = prefix + accepted + L"!123";
    for (int arrow : {VK_LEFT, VK_DOWN}) {
        type(arrow == VK_LEFT ? "4" : "HASHI");
        lead += arrow == VK_LEFT ? L"4" : L"橋";
        expect(ctx.Get(), owner, lead + L"後");
        keyboard[VK_SHIFT] = 0x80;
        key(arrow, 0, false);
        keyboard[VK_SHIFT] = 0;
        expectCommitted(ctx.Get());
    }
    if (window) checkList(window, nullptr);
    std::cout << "PASS: literal text and Shift+arrows preserve host cursor movement" << std::endl;
    // Type at full speed, including the arrow. The Windows-only preview ends
    // in 図る; neither the first selection nor a rapid Enter should freeze it.
    const auto reading = "SHINDOMODERUWOTSUKATTEGAZOUNOSHINDOWOSUITEISHITEKARAJISHINNOSHINDOWOHAKARU";
    const auto sentence = L"深度モデルを使って画像の深度を推定してから地震の震度を測る";
    type(reading);
    auto pressed = GetTickCount64();
    key(VK_LEFT);
    auto elapsed = GetTickCount64() - pressed;
    expect(ctx.Get(), owner, lead + sentence + L"後");
    clause((lead + sentence + L"後").c_str(), L"測る");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, lead + L"後");
    type(reading);
    pressed = GetTickCount64();
    key(VK_RETURN);
    auto enterElapsed = GetTickCount64() - pressed;
    key(VK_IME_OFF);
    english();
    clause((lead + sentence + L"後").c_str(), L"");
    key(VK_IME_ON);
    std::cout << "PASS: immediate long input, Left " << elapsed << " ms, Enter " << enterElapsed
              << " ms, mode switch before suffix" << std::endl;
    if (tip) {
        type(reading);
        key(VK_RETURN);
        REQUIRE(host.keys->OnSetFocus(FALSE));
        expectCommitted(ctx.Get());
        REQUIRE(host.keys->OnSetFocus(TRUE));
        type("TSU");
        expect(ctx.Get(), owner, lead + sentence + sentence + L"つ後");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, lead + sentence + sentence + L"後");
        std::cout << "PASS: immediate focus change after Enter, no late edits or duplicate input" << std::endl;
        type("SHASHINWOMITA");
        shifted('1');
        key(VK_LEFT);
        key(VK_UP);
        key(VK_UP);
        auto correctedEnd = lead + sentence + sentence + L"写真をみた！";
        clause((correctedEnd + L"後").c_str(), L"みた");
        type("TSU");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, correctedEnd + L"後");
        expectCommitted(ctx.Get());
        // Let the broker process the accepted correction before its job closes.
        type("TOUKYOU");
        expect(ctx.Get(), owner, correctedEnd + L"東京後");
        key(VK_ESCAPE);
        expect(ctx.Get(), owner, correctedEnd + L"後");
        std::cout << "PASS: TSF keep the corrected sentence before a suffix when canceling the next input" << std::endl;
        REQUIRE(tip->Deactivate());
        ComPtr<ITfLangBarItem> item;
        if (bar->GetItem(GUID_LBI_INPUTMODE, &item) == S_OK && item)
            throw std::runtime_error("Stale HamType tray button");
    }
    if (window) { DestroyCaret(); DestroyWindow(window); }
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
    try {
        test(argc > 1 ? argv[1] : L"app\\HamTypeHost.dll", argc == 3 && wcscmp(argv[2], L"--update") == 0);
        std::cout << "PASS: native TSF composition and local model" << std::endl;
    }
    catch (const std::exception& e) { std::cerr << e.what() << std::endl; return 1; }
    CoUninitialize();
    return 0;
}
