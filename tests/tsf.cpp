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

static void checkList(HWND owner, const wchar_t* selected, const wchar_t* other = nullptr) {
    HWND list = candidateList(owner);
    if (!selected && !list) return;
    if (!list || !selected || GetFocus() != owner) throw std::runtime_error("Wrong popup lifetime or focus");
    int count = static_cast<int>(SendMessageW(list, LB_GETCOUNT, 0, 0));
    int index = static_cast<int>(SendMessageW(list, LB_GETCURSEL, 0, 0));
    bool found = !other;
    if (index < 0 || index >= count) throw std::runtime_error("No active candidate");
    for (int i = 0; i < count; ++i) {
        auto length = SendMessageW(list, LB_GETTEXTLEN, i, 0);
        if (length <= 0) throw std::runtime_error("Empty candidate");
        std::wstring value(length + 1, 0);
        SendMessageW(list, LB_GETTEXT, i, reinterpret_cast<LPARAM>(value.data()));
        value.resize(length);
        if (i == index && value != selected) throw std::runtime_error("Incorrect selected candidate");
        if (other && value == other) found = true;
    }
    if (!found) throw std::runtime_error("Alternative missing from list");
}

static void checkPopup() {
    HWND host = CreateWindowExW(WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE, L"STATIC", nullptr, WS_POPUP,
                                 0, 0, 10, 10, nullptr, nullptr, module, nullptr);
    if (!host) throw std::runtime_error("Cannot create popup owner");
    HWND focus = GetFocus();
    CandidateList menu;
    menu.update(host, {L"一", L"二", L"三", L"四", L"五", L"六", L"七", L"八", L"九"}, 8);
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
    auto accepts = [&](WPARAM code, LPARAM lp) {
        BOOL eaten = FALSE;
        REQUIRE(installed ? keyboardManager->TestKeyDown(code, lp, &eaten) :
                            host.keys->OnTestKeyDown(ctx.Get(), code, lp, &eaten));
        return eaten != FALSE;
    };
    auto key = [&](WPARAM code, LPARAM extra = 0) {
        BOOL eaten = FALSE;
        LPARAM lp = 1 | extra;
        if (!(extra & 0xff0000)) lp |= MapVirtualKeyW(static_cast<UINT>(code), MAPVK_VK_TO_VSC) << 16;
        if (!accepts(code, lp)) { std::cerr << "test rejected " << code << std::endl; throw std::runtime_error("test key"); }
        REQUIRE(installed ? keyboardManager->KeyDown(code, lp, &eaten) :
                            host.keys->OnKeyDown(ctx.Get(), code, lp, &eaten));
        if (!eaten) { std::cerr << "key rejected " << code << std::endl; throw std::runtime_error("key"); }
    };
    auto type = [&](std::string_view keys) { for (char c : keys) key(static_cast<WPARAM>(c)); };
    if (installed && GetForegroundWindow() != window) throw std::runtime_error("Test window lost focus");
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
        expect(ctx.Get(), owner, L"葵");
        auto next = publish("composing");
        key(VK_DOWN);
        expect(ctx.Get(), owner, L"青井");
        key(VK_RETURN);
        if (GetModuleHandleA(next.c_str())) throw std::runtime_error("Replaced an active composition");
        type("DESU");
        expect(ctx.Get(), owner, L"青井です");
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
        type("AOI");
        key(VK_SPACE);
        expect(ctx.Get(), owner, L"青井です葵");
        key(VK_RETURN);
        if (GetModuleHandleA(missing.c_str()) || !GetModuleHandleA(next.c_str()) || host.keys.Get() != sink)
            throw std::runtime_error("Lost key subscription on failed update");
        REQUIRE(tip->Deactivate());
        REQUIRE(doc->Pop(TF_POPF_ALL));
        REQUIRE(tm->Deactivate());
        return;
    }
    // No wait for the broker, automatic conversion, or initial list before ↓.
    type("AOI");
    key(VK_SPACE);
    key(VK_DOWN);
    expect(ctx.Get(), owner, L"青井");
    if (window) checkList(window, L"青井", L"葵");
    key(VK_ESCAPE);
    expectCommitted(ctx.Get());
    if (window) checkList(window, nullptr);
    std::cout << "PASS: immediate Space and arrow, cancellation closes candidates" << std::endl;
    type("TSU");
    expect(ctx.Get(), owner, L"つ");
    key(VK_BACK);
    expect(ctx.Get(), owner, L"");
    expectCommitted(ctx.Get());
    type("TOUKYOU");
    expect(ctx.Get(), owner, L"東京");
    key(VK_BACK);
    expect(ctx.Get(), owner, L"東");
    key(VK_BACK);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: Backspace removes displayed kana and kanji" << std::endl;
    type("AOI");
    expect(ctx.Get(), owner, L"青い");
    if (window) checkList(window, nullptr);
    key(VK_SPACE);
    expect(ctx.Get(), owner, L"葵");
    if (window) checkList(window, L"葵", L"青井");
    key(VK_UP);
    expect(ctx.Get(), owner, L"青い");
    key(VK_LEFT);
    expect(ctx.Get(), owner, L"アオイ");
    key(VK_RIGHT);
    key(VK_DOWN);
    expect(ctx.Get(), owner, L"葵");
    type("DESU");
    expect(ctx.Get(), owner, L"葵です");
    if (window) checkList(window, nullptr);
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: Windows dictionary alternatives for unregistered readings" << std::endl;
    auto clause = [&](const wchar_t* value, const wchar_t* selected) {
        TestEdit read(ctx.Get());
        read.checkTarget = true;
        HRESULT hr;
        REQUIRE(ctx->RequestEditSession(owner, &read, TF_ES_READ | TF_ES_SYNC, &hr));
        REQUIRE(hr);
        if (read.result != value || read.selected != selected || read.marked != selected) {
            std::cerr << utf8(read.result) << " selected [" << utf8(read.selected)
                      << "] highlighted [" << utf8(read.marked) << "]" << std::endl;
            throw std::runtime_error("Wrong conversion target or text");
        }
    };
    type("AOISANTORENRAKUSHIYOU");
    const auto original = L"青井さんと連絡しよう", corrected = L"葵さんと連絡しよう";
    expect(ctx.Get(), owner, original);
    key(VK_SPACE);
    clause(original, L"青井");
    if (window) checkList(window, L"青井", L"葵");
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
    clause(L"葵さんと連絡仕様", L"仕様");
    keyboard[VK_SHIFT] = 0x80;
    if (!SetKeyboardState(keyboard)) throw std::runtime_error("Shift down");
    key(VK_SPACE);
    key(VK_TAB);
    keyboard[VK_SHIFT] = 0;
    if (!SetKeyboardState(keyboard)) throw std::runtime_error("Shift up");
    clause(corrected, L"連絡");
    key(VK_LEFT);
    type("NE");
    expect(ctx.Get(), owner, L"葵さんと連絡しようね");
    clause(L"葵さんと連絡しようね", L"");
    key(VK_ESCAPE);
    expect(ctx.Get(), owner, L"");
    std::cout << "PASS: TSF clause selection, arrows, wrap, independent corrections and resume" << std::endl;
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
    const auto before = text(ctx.Get(), owner);
    auto english = [&]() {
        expectCommitted(ctx.Get());
        if (window) checkList(window, nullptr);
        const int direct[] = {'A', '1', VK_SPACE, VK_OEM_PERIOD, VK_BACK, VK_RETURN, VK_ESCAPE, VK_LEFT, VK_RIGHT, VK_UP, VK_DOWN};
        for (int vk : direct)
            if (accepts(vk, 1)) throw std::runtime_error("Intercepted English input");
    };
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
    if (!SetKeyboardState(keyboard)) throw std::runtime_error("Alt down");
    key(VK_OEM_3, (1L << 29) | (0x29 << 16));
    keyboard[VK_MENU] = 0;
    if (!SetKeyboardState(keyboard)) throw std::runtime_error("Alt up");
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
    type("AOI");
    key(VK_SPACE);
    expect(ctx.Get(), owner, start + L"葵後");
    TestEdit close(ctx.Get());
    close.closeDuringRead = state.Get();
    close.owner = owner;
    REQUIRE(ctx->RequestEditSession(owner, &close, TF_ES_READ | TF_ES_SYNC, &written));
    REQUIRE(written);
    expect(ctx.Get(), owner, start + L"葵後");
    english();
    TestEdit word(ctx.Get(), L"hello world");
    REQUIRE(ctx->RequestEditSession(owner, &word, TF_ES_READWRITE | TF_ES_SYNC, &written));
    REQUIRE(written);
    REQUIRE(state->SetValue(owner, &mode));
    type("DESU");
    key(VK_RETURN);
    expect(ctx.Get(), owner, start + L"葵hello worldです後");
    expectCommitted(ctx.Get());
    std::cout << "PASS: external switch while locked, mixed input before existing suffix" << std::endl;
    const auto prefix = start + L"葵hello worldです";
    type("AOISANTORENRAKUSHIYOU");
    key(VK_SPACE);
    key(VK_SPACE);
    clause((prefix + corrected + L"後").c_str(), L"葵");
    key(VK_IME_OFF);
    english();
    clause((prefix + corrected + L"後").c_str(), L"");
    TestEdit after(ctx.Get(), L"!");
    REQUIRE(ctx->RequestEditSession(owner, &after, TF_ES_READWRITE | TF_ES_SYNC, &written));
    REQUIRE(written);
    expect(ctx.Get(), owner, prefix + corrected + L"!後");
    std::cout << "PASS: IME off restores caret after the sentence, not the selected name" << std::endl;
    if (tip) {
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
