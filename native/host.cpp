#include "attribute.h"
#include "input.h"
#include <memory>
#include <mutex>

HMODULE module;
BOOL APIENTRY DllMain(HMODULE handle, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) module = handle;
    return TRUE;
}

namespace {
// The installer publishes HamType.files last, by atomic replacement. Its
// first record is always the versioned input DLL. Never accept a path here.
std::wstring implementation(const std::wstring& manifest) {
    HANDLE file = CreateFileW(manifest.c_str(), GENERIC_READ,
        FILE_SHARE_READ | FILE_SHARE_WRITE | FILE_SHARE_DELETE, nullptr, OPEN_EXISTING, 0, nullptr);
    if (file == INVALID_HANDLE_VALUE) return {};
    constexpr std::string_view prefix = "HamTypeInput.";
    constexpr size_t length = prefix.size() + 32 + 4;
    char line[66 + length + 1];
    DWORD bytes = 0;
    BOOL ok = ReadFile(file, line, sizeof line, &bytes, nullptr);
    CloseHandle(file);
    constexpr std::string_view hex = "0123456789ABCDEF";
    if (!ok || bytes != sizeof line || std::string_view(line, 64).find_first_not_of(hex) != std::string_view::npos ||
        line[64] != ' ' || line[65] != ' ' ||
        (line[66 + length] != '\r' && line[66 + length] != '\n')) return {};
    std::string_view name(line + 66, length);
    if (name.substr(0, prefix.size()) != prefix || name.substr(length - 4) != ".dll" ||
        name.substr(prefix.size(), 32).find_first_not_of(hex) != std::string_view::npos)
        return {};
    return std::wstring(name.begin(), name.end());
}

// Multiple editing threads can use the same generation. Share the loader
// reference, but never share a thread's input state or any of its COM objects.
struct Image {
    std::wstring name;
    HMODULE image = nullptr;
    CanUnloadInput unused = nullptr;
    CreateInputV1 create = nullptr;
    ~Image() {
        // TSF may still hold a compartment, composition or menu callback.
        if (image && (!unused || unused() == S_OK)) FreeLibrary(image);
    }
    HRESULT load(const std::wstring& folder) {
        image = LoadLibraryExW((folder + name).c_str(), nullptr, LOAD_LIBRARY_SEARCH_SYSTEM32);
        if (!image) return HRESULT_FROM_WIN32(GetLastError());
        unused = reinterpret_cast<CanUnloadInput>(GetProcAddress(image, "HamTypeCanUnload"));
        create = reinterpret_cast<CreateInputV1>(GetProcAddress(image, "HamTypeCreateInputV1"));
        return create && unused ? S_OK : E_NOINTERFACE;
    }
};

struct Backend {
    std::shared_ptr<Image> library; // released after input
    ComPtr<InputV1> input;
    HRESULT load(const std::wstring& folder, std::wstring name) {
        static std::mutex lock;
        static std::weak_ptr<Image> latest;
        {
            std::lock_guard guard(lock);
            library = latest.lock();
        }
        if (!library || library->name != name) {
            // Don't hold our mutex across the Windows loader lock.
            auto next = std::make_shared<Image>();
            next->name = std::move(name);
            CHECK_HR(next->load(folder));
            std::shared_ptr<Image> concurrent;
            {
                std::lock_guard guard(lock);
                concurrent = latest.lock();
                if (!concurrent || concurrent->name != next->name) latest = next;
            }
            if (concurrent && concurrent->name == next->name) {
                // Our duplicate loader reference was never used for input.
                next->unused = nullptr;
                library = std::move(concurrent);
            } else library = std::move(next);
        }
        CHECK_HR(library->create(&input));
        return input ? S_OK : E_FAIL;
    }
};

// Only this COM object is registered with Windows. Its key subscription stays
// in place for the life of the activation, even across several updates.
class Host final : public ITfTextInputProcessorEx, public ITfKeyEventSink,
                   public ITfDisplayAttributeProvider, private Ref {
    const std::wstring folder = directory(), manifest = folder + L"HamType.files";
    ComPtr<ITfThreadMgr> manager;
    TfClientId client = TF_CLIENTID_NULL;
    std::shared_ptr<Backend> active;
    FILETIME checked{};
    bool changing = false, registered = false, tested = false;
    BOOL foreground = TRUE;

    HRESULT refresh() {
        if (!manager || (active && (active.use_count() > 1 || !active->input->Idle()))) return S_FALSE;
        WIN32_FILE_ATTRIBUTE_DATA file{};
        if (!GetFileAttributesExW(manifest.c_str(), GetFileExInfoStandard, &file)) return E_FAIL;
        if (active && CompareFileTime(&checked, &file.ftLastWriteTime) == 0) return S_FALSE;
        auto name = implementation(manifest);
        if (name.empty()) return E_FAIL;
        if (active && active->library->name == name) { checked = file.ftLastWriteTime; return S_FALSE; }
        auto next = std::make_shared<Backend>();
        CHECK_HR(next->load(folder, std::move(name)));

        auto previous = std::move(active);
        BOOL mode = previous ? previous->input->Japanese() : TRUE;
        if (previous) previous->input->Detach();
        if (!manager) return E_FAIL;
        HRESULT hr = next->input->Attach(manager.Get(), client, mode);
        if (SUCCEEDED(hr)) {
            checked = file.ftLastWriteTime;
            active = std::move(next);
        } else if (previous && manager && SUCCEEDED(previous->input->Attach(manager.Get(), client, mode))) {
            active = std::move(previous);
        }
        if (active && !manager) { active->input->Detach(); active.reset(); }
        if (active && !foreground) active->input->OnSetFocus(FALSE);
        return hr;
    }
    HRESULT update() noexcept {
        if (changing) return S_FALSE;
        changing = true;
        HRESULT hr;
        try { hr = refresh(); }
        catch (...) { hr = E_OUTOFMEMORY; }
        changing = false;
        return hr;
    }

public:
    ULONG STDMETHODCALLTYPE AddRef() override { return retain(); }
    ULONG STDMETHODCALLTYPE Release() override { return release(); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id == IID_IUnknown || id == IID_ITfTextInputProcessor || id == IID_ITfTextInputProcessorEx)
            *out = static_cast<ITfTextInputProcessorEx*>(this);
        else if (id == IID_ITfKeyEventSink) *out = static_cast<ITfKeyEventSink*>(this);
        else if (id == IID_ITfDisplayAttributeProvider) *out = static_cast<ITfDisplayAttributeProvider*>(this);
        else return E_NOINTERFACE;
        AddRef(); return S_OK;
    }
    HRESULT STDMETHODCALLTYPE EnumDisplayAttributeInfo(IEnumTfDisplayAttributeInfo** out) override {
        if (!out) return E_POINTER;
        *out = new (std::nothrow) AttributeEnum;
        return *out ? S_OK : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE GetDisplayAttributeInfo(REFGUID id, ITfDisplayAttributeInfo** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != targetId) return E_INVALIDARG;
        *out = new (std::nothrow) TargetAttribute;
        return *out ? S_OK : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE Activate(ITfThreadMgr* tm, TfClientId id) override { return ActivateEx(tm, id, 0); }
    HRESULT STDMETHODCALLTYPE ActivateEx(ITfThreadMgr* tm, TfClientId id, DWORD flags) override {
        if (!tm || manager || changing || (flags & TF_TMAE_SECUREMODE)) return E_FAIL;
        ComPtr<ITfKeystrokeMgr> keys;
        CHECK_HR(tm->QueryInterface(IID_PPV_ARGS(&keys)));
        manager = tm;
        client = id;
        foreground = TRUE;
        HRESULT hr = update();
        if (SUCCEEDED(hr) && active) {
            hr = keys->AdviseKeyEventSink(client, this, TRUE);
            if (SUCCEEDED(hr)) { registered = true; return S_OK; }
        }
        Deactivate();
        return FAILED(hr) ? hr : E_FAIL;
    }
    HRESULT STDMETHODCALLTYPE Deactivate() override {
        tested = false;
        auto tm = std::move(manager);
        auto current = std::move(active);
        if (current) current->input->Detach();
        ComPtr<ITfKeystrokeMgr> keys;
        if (registered && tm && SUCCEEDED(tm.As(&keys))) keys->UnadviseKeyEventSink(client);
        registered = false;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnSetFocus(BOOL on) override {
        foreground = on;
        if (!on) tested = false;
        else if (!tested) update();
        auto current = active;
        return current ? current->input->OnSetFocus(on) : S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnTestKeyDown(ITfContext* ctx, WPARAM vk, LPARAM lp, BOOL* eaten) override {
        // Never swap between testing a key and delivering that key.
        update();
        auto current = active;
        *eaten = FALSE;
        HRESULT hr = current ? current->input->OnTestKeyDown(ctx, vk, lp, eaten) : S_OK;
        tested = SUCCEEDED(hr) && *eaten;
        return hr;
    }
    HRESULT STDMETHODCALLTYPE OnKeyDown(ITfContext* ctx, WPARAM vk, LPARAM lp, BOOL* eaten) override {
        if (!tested) update();
        tested = false;
        auto current = active;
        *eaten = FALSE;
        return current ? current->input->OnKeyDown(ctx, vk, lp, eaten) : S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnTestKeyUp(ITfContext* ctx, WPARAM vk, LPARAM lp, BOOL* eaten) override {
        auto current = active;
        *eaten = FALSE;
        return current ? current->input->OnTestKeyUp(ctx, vk, lp, eaten) : S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnKeyUp(ITfContext* ctx, WPARAM vk, LPARAM lp, BOOL* eaten) override {
        auto current = active;
        *eaten = FALSE;
        return current ? current->input->OnKeyUp(ctx, vk, lp, eaten) : S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnPreservedKey(ITfContext* ctx, REFGUID key, BOOL* eaten) override {
        auto current = active;
        *eaten = FALSE;
        return current ? current->input->OnPreservedKey(ctx, key, eaten) : S_OK;
    }
};

class Factory final : public IClassFactory, private Ref {
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != IID_IUnknown && id != IID_IClassFactory) return E_NOINTERFACE;
        *out = static_cast<IClassFactory*>(this); AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return retain(); }
    ULONG STDMETHODCALLTYPE Release() override { return release(); }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID id, void** out) override {
        if (outer) return CLASS_E_NOAGGREGATION;
        try {
            auto host = new Host;
            HRESULT hr = host->QueryInterface(id, out);
            host->Release();
            return hr;
        } catch (...) { return E_OUTOFMEMORY; }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override { objects += lock ? 1 : -1; return S_OK; }
};
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID id, void** out) {
    if (clsid != serviceId) return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = new (std::nothrow) Factory;
    if (!factory) return E_OUTOFMEMORY;
    HRESULT hr = factory->QueryInterface(id,out);
    factory->Release();
    return hr;
}
STDAPI DllCanUnloadNow() { return Ref::objects == 0 ? S_OK : S_FALSE; }
