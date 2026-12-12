// Real Windows TSF document, in this process only. Does not register the test TIP or send keys to the desktop.
#include "../native/common.h"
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
    throw std::runtime_error("unexpected text");
}

static void test(const wchar_t* path) {
    auto dll = LoadLibraryW(path);
    if (!dll) throw std::runtime_error("TIP DLL not found");
    using GetClass = HRESULT(WINAPI*)(REFCLSID,REFIID,void**);
    auto factoryFunc = reinterpret_cast<GetClass>(GetProcAddress(dll, "DllGetClassObject"));
    ComPtr<IClassFactory> factory;
    REQUIRE(factoryFunc(serviceId, IID_PPV_ARGS(&factory)));
    ComPtr<ITfTextInputProcessor> tip;
    REQUIRE(factory->CreateInstance(nullptr, IID_PPV_ARGS(&tip)));

    ComPtr<ITfThreadMgrEx> tm;
    REQUIRE(CoCreateInstance(CLSID_TF_ThreadMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&tm)));
    TfClientId owner;
    REQUIRE(tm->ActivateEx(&owner, TF_TMAE_NOACTIVATETIP));
    ComPtr<ITfDocumentMgr> doc;
    ComPtr<ITfContext> ctx;
    TfEditCookie ec;
    REQUIRE(tm->CreateDocumentMgr(&doc));
    REQUIRE(doc->CreateContext(owner, 0, nullptr, &ctx, &ec));
    REQUIRE(doc->Push(ctx.Get()));
    REQUIRE(tm->SetFocus(doc.Get()));
    BYTE keyboard[256]{};
    if (!SetKeyboardState(keyboard)) throw std::runtime_error("No test thread keyboard state");
    TestThread host(tm.Get());
    REQUIRE(tip->Activate(&host, owner));
    auto sink = host.keys;
    if (!sink) throw std::runtime_error("No key sink");
    auto key = [&](WPARAM code) {
        BOOL eaten = FALSE;
        REQUIRE(sink->OnTestKeyDown(ctx.Get(), code, 0, &eaten));
        if (!eaten) { std::cerr << "test rejected " << code << std::endl; throw std::runtime_error("test key"); }
        REQUIRE(sink->OnKeyDown(ctx.Get(), code, 0, &eaten));
        if (!eaten) { std::cerr << "key rejected " << code << std::endl; throw std::runtime_error("key"); }
    };
    auto type = [&](std::string_view keys) { for (char c : keys) key(static_cast<WPARAM>(c)); };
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
    REQUIRE(tip->Deactivate());
    REQUIRE(doc->Pop(TF_POPF_ALL));
    REQUIRE(tm->Deactivate());
}

int wmain(int argc, wchar_t** argv) {
    // Keep the on-demand test engine in the test process's job, so it releases the build
    // directory as soon as this program exits (instead of waiting for the idle timeout).
    HANDLE group = CreateJobObjectW(nullptr, nullptr);
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION limits{};
    limits.BasicLimitInformation.LimitFlags = JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE;
    if (!group || !SetInformationJobObject(group, JobObjectExtendedLimitInformation, &limits, sizeof(limits)) ||
        !AssignProcessToJobObject(group, GetCurrentProcess())) return 3;
    HRESULT hr = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(hr)) return 2;
    try { test(argc > 1 ? argv[1] : L"app\\HamTypeTip.dll"); std::cout << "PASS: native TSF composition and local model" << std::endl; }
    catch (const std::exception& e) { std::cerr << e.what() << std::endl; return 1; }
    CoUninitialize();
    return 0;
}
