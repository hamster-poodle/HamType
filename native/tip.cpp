#include "channel.h"
#include "tray.h"
#include "attribute.h"
#include "candidates.h"
#include <ime.h>

HMODULE module;

BOOL APIENTRY DllMain(HMODULE handle, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) module = handle;
    return TRUE;
}

static bool flag(IUnknown* owner, REFGUID id, bool fallback = false) {
    ComPtr<ITfCompartmentMgr> manager;
    ComPtr<ITfCompartment> item;
    if (!owner || FAILED(owner->QueryInterface(IID_PPV_ARGS(&manager))) ||
        FAILED(manager->GetCompartment(id, &item))) return fallback;
    VARIANT value{};
    bool result = item->GetValue(&value) == S_OK && value.vt == VT_I4 ? value.lVal != 0 : fallback;
    VariantClear(&value);
    return result;
}

static bool canEdit(ITfContext* ctx) {
    TF_STATUS status{};
    return ctx && SUCCEEDED(ctx->GetStatus(&status)) && !(status.dwDynamicFlags & TF_SD_READONLY)
        && !flag(ctx, GUID_COMPARTMENT_KEYBOARD_DISABLED) && !flag(ctx, GUID_COMPARTMENT_EMPTYCONTEXT);
}

static bool privateInput(ITfContext* ctx, TfEditCookie ec, ITfRange* range) {
    ComPtr<ITfReadOnlyProperty> prop;
    if (FAILED(ctx->GetAppProperty(GUID_PROP_INPUTSCOPE, &prop)) || !prop) return false;
    VARIANT v{};
    ComPtr<ITfInputScope> scope;
    if (prop->GetValue(ec, range, &v) == S_OK && v.vt == VT_UNKNOWN && v.punkVal)
        v.punkVal->QueryInterface(IID_PPV_ARGS(&scope));
    VariantClear(&v);
    if (!scope) return false;
    InputScope* list = nullptr;
    UINT n = 0;
    bool block = false;
    if (SUCCEEDED(scope->GetInputScopes(&list, &n))) {
        for (UINT i = 0; i < n; ++i) {
            const auto s = list[i];
            if (s == IS_PASSWORD || s == IS_PRIVATE || s == IS_NUMERIC_PASSWORD ||
                s == IS_NUMERIC_PIN || s == IS_ALPHANUMERIC_PIN || s == IS_ALPHANUMERIC_PIN_SET)
                block = true;
        }
    }
    CoTaskMemFree(list);
    return block;
}

class Tip final : public ITfTextInputProcessorEx, public ITfKeyEventSink, public ITfCompositionSink,
                  public ITfCompartmentEventSink, public ITfDisplayAttributeProvider, private Ref {
    ComPtr<ITfThreadMgr> manager;
    ComPtr<ITfLangBarItemMgr> bar;
    ComPtr<Tray> tray;
    ComPtr<ITfCompartment> openState;
    ComPtr<ITfSource> changes;
    DWORD changeCookie = TF_INVALID_COOKIE;
    bool japaneseMode = true;
    ComPtr<ITfContext> context;
    ComPtr<ITfComposition> composition;
    ComPtr<ITfRange> target;
    TfGuidAtom targetAtom = TF_INVALID_GUIDATOM;
    TfClientId client = TF_CLIENTID_NULL;
    HWND timer = nullptr;
    Channel channel;
    CandidateList candidates;
    std::wstring shown;
    bool registered = false, foreground = true, busy = false;
    bool commitPending = false, choosing = false, pending = false;
    static constexpr UINT CommitMessage = WM_APP + 1;
    static constexpr wchar_t Pass = 0xffff, Flush = 0xfffe, Position = 0xfffd;

    class Edit final : public ITfEditSession, private Ref {
        ComPtr<Tip> owner;
        ComPtr<ITfContext> ctx;
        wchar_t key;
    public:
        Edit(Tip* tip, ITfContext* target, wchar_t input) : owner(tip), ctx(target), key(input) {}
        ULONG STDMETHODCALLTYPE AddRef() override { return retain(); }
        ULONG STDMETHODCALLTYPE Release() override { return release(); }
        HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
            if (!out) return E_POINTER;
            *out = nullptr;
            if (id != IID_IUnknown && id != IID_ITfEditSession) return E_NOINTERFACE;
            *out = static_cast<ITfEditSession*>(this); AddRef(); return S_OK;
        }
        HRESULT STDMETHODCALLTYPE DoEditSession(TfEditCookie cookie) override {
            try { return owner->apply(ctx.Get(), cookie, key); }
            catch (...) { owner->clear(); return E_FAIL; }
        }
    };

    static LRESULT CALLBACK dispatch(HWND window, UINT msg, WPARAM wp, LPARAM lp) {
        auto self = reinterpret_cast<Tip*>(GetWindowLongPtrW(window, GWLP_USERDATA));
        if ((msg == WM_TIMER || msg == CommitMessage || msg == CandidateList::PickMessage) &&
                self && self->context && !self->busy) {
            ComPtr<Tip> keep(self);
            if (self->commitPending) self->finish(L'\r');
            else if (msg == CandidateList::PickMessage) {
                int index = self->candidates.takeClick();
                if (index >= 0 && self->foreground && self->focused() && self->activeWindow())
                    self->edit(self->context.Get(), static_cast<wchar_t>(0x100 + index));
            }
            else if (msg == WM_TIMER) {
                if (!self->foreground || !self->focused()) self->finish();
                else if (self->pending) self->edit(self->context.Get(), 0);
                else if (self->candidates.active()) {
                    if (!self->activeWindow() || self->edit(self->context.Get(), Position) == S_FALSE)
                        self->finish();
                }
            }
            return 0;
        }
        return DefWindowProcW(window,msg,wp,lp);
    }

    bool focused() {
        ComPtr<ITfDocumentMgr> doc;
        ComPtr<ITfContext> top;
        return manager && SUCCEEDED(manager->GetFocus(&doc)) && doc &&
               SUCCEEDED(doc->GetTop(&top)) && top.Get() == context.Get();
    }

    void clear() {
        if (timer) KillTimer(timer, 1);
        candidates.close();
        choosing = pending = commitPending = false;
        channel.close();
        target.Reset();
        context.Reset();
        composition.Reset();
        shown.clear();
    }

    void finish(wchar_t key = Flush) {
        if (!context) return;
        if (commitPending) key = L'\r';
        HRESULT hr = busy ? TF_E_LOCKED : edit(context.Get(), key);
        // An external IME-off notification may arrive inside a read-only edit.
        // Releasing our pointer then would leave the host's composition alive.
        // Finish once the lock is released, before polling or starting new text.
        if (key == L'\r' && (hr == TF_E_LOCKED || hr == TF_E_SYNCHRONOUS)) {
            if (!commitPending) {
                commitPending = true;
                PostMessageW(timer, CommitMessage, 0, 0);
            }
            return;
        }
        if (!busy && hr != S_OK) clear();
    }

    HRESULT edit(ITfContext* ctx, wchar_t key) {
        if (busy || !ctx) return E_FAIL;
        ComPtr<Edit> session;
        session.Attach(new (std::nothrow) Edit(this, ctx, key));
        if (!session) return E_OUTOFMEMORY;
        HRESULT status = E_FAIL;
        busy = true;
        DWORD flags = key == Position ? TF_ES_READ : TF_ES_READWRITE;
        HRESULT request = ctx->RequestEditSession(client, session.Get(), TF_ES_SYNC | flags, &status);
        busy = false;
        if (request != S_OK) DIAG(request);
        if (status != S_OK) DIAG(status);
        return FAILED(request) ? request : status;
    }

    HRESULT begin(ITfContext* ctx, TfEditCookie cookie, ITfRange* range) {
        ComPtr<ITfContextComposition> owner;
        CHECK_HR(ctx->QueryInterface(IID_PPV_ARGS(&owner)));
        CHECK_HR(owner->StartComposition(cookie, range, this, &composition));
        if (!composition) return TF_E_COMPOSITION_REJECTED;
        context = ctx;
        return S_OK;
    }

    void highlight(TfEditCookie cookie, bool enabled) {
        ComPtr<ITfProperty> style;
        if (!target || !context || targetAtom == TF_INVALID_GUIDATOM ||
            FAILED(context->GetProperty(GUID_PROP_ATTRIBUTE, &style)) || !style) return;
        if (enabled) {
            VARIANT value{};
            value.vt = VT_I4;
            value.lVal = targetAtom;
            style->SetValue(cookie, target.Get(), &value);
        } else style->Clear(cookie, target.Get());
    }

    HRESULT end(TfEditCookie cookie) {
        candidates.close();
        highlight(cookie, false);
        ComPtr<ITfComposition> active = std::move(composition);
        target.Reset();
        shown.clear();
        return active ? active->EndComposition(cookie) : S_OK;
    }

    // Only edit while the host still has our caret or our exact clause selected.
    bool ownsSelection(ITfContext* ctx, TfEditCookie cookie) {
        TF_SELECTION selection{};
        ULONG count = 0;
        if (FAILED(ctx->GetSelection(cookie, TF_DEFAULT_SELECTION, 1, &selection, &count)) || !count) return false;
        ComPtr<ITfRange> current;
        current.Attach(selection.range);
        BOOL start = FALSE, end = FALSE;
        if (target) {
            current->IsEqualStart(cookie, target.Get(), TF_ANCHOR_START, &start);
            current->IsEqualEnd(cookie, target.Get(), TF_ANCHOR_END, &end);
        } else {
            ComPtr<ITfRange> range;
            current->IsEmpty(cookie, &start);
            if (SUCCEEDED(composition->GetRange(&range)))
                current->IsEqualStart(cookie, range.Get(), TF_ANCHOR_END, &end);
        }
        return start && end;
    }

    HRESULT replace(TfEditCookie cookie, std::wstring_view value, LONG start = 0, LONG length = 0) {
        if (value == shown && !target && !length) return S_OK;
        ComPtr<ITfRange> range;
        CHECK_HR(composition->GetRange(&range));
        highlight(cookie, false);
        target.Reset();
        if (value != shown) {
            CHECK_HR(range->SetText(cookie, 0, value.data(), static_cast<LONG>(value.size())));
            shown = value;
        }
        // A clause change may move just the selection. Enter must still restore
        // the caret to the sentence end even if no character changed.
        if (length) {
            LONG moved = 0, tail = start + length - static_cast<LONG>(value.size());
            CHECK_HR(range->ShiftStart(cookie, start, &moved, nullptr));
            if (moved != start) return E_FAIL;
            CHECK_HR(range->ShiftEnd(cookie, tail, &moved, nullptr));
            if (moved != tail) return E_FAIL;
        } else CHECK_HR(range->Collapse(cookie, TF_ANCHOR_END));
        TF_SELECTION selection{range.Get(), {length ? TF_AE_END : TF_AE_NONE, FALSE}};
        if (!context) return TF_E_DISCONNECTED;
        CHECK_HR(context->SetSelection(cookie, 1, &selection));
        if (length && composition) {
            target = range;
            highlight(cookie, true);
        }
        return S_OK;
    }

    static HWND activeWindow() {
        HWND focus = GetFocus();
        HWND owner = focus ? GetAncestor(focus, GA_ROOT) : nullptr;
        return owner == GetForegroundWindow() ? owner : nullptr;
    }

    void position(TfEditCookie cookie) {
        HWND owner = activeWindow();
        if (!owner || !target || !context) { candidates.hide(); return; }
        ComPtr<ITfContextView> view;
        RECT anchor{};
        BOOL clipped = FALSE;
        if (SUCCEEDED(context->GetActiveView(&view)) && view &&
            SUCCEEDED(view->GetTextExt(cookie, target.Get(), &anchor, &clipped)) &&
            anchor.bottom > anchor.top) {
            candidates.position(owner, anchor);
            return;
        }
        // Some controls cannot provide layout during their write lock. Prefer the
        // system caret there; the next read-only pass can follow the actual span.
        GUITHREADINFO info{sizeof(info)};
        if (GetGUIThreadInfo(GetCurrentThreadId(), &info) && info.hwndCaret &&
                info.rcCaret.bottom > info.rcCaret.top) {
            anchor = info.rcCaret;
            MapWindowPoints(info.hwndCaret, nullptr, reinterpret_cast<POINT*>(&anchor), 2);
            candidates.position(owner, anchor);
        } else candidates.hide();
    }

    HRESULT apply(ITfContext* ctx, TfEditCookie cookie, wchar_t key) {
        if (key == Position) {
            if (!composition || !canEdit(ctx) || !ownsSelection(ctx, cookie)) return S_FALSE;
            position(cookie);
            return S_OK;
        }
        if (key == Flush) {
            if (target && ownsSelection(ctx, cookie)) replace(cookie, shown);
            end(cookie);
            clear();
            return S_OK;
        }
        if (!canEdit(ctx)) { end(cookie); clear(); return S_FALSE; }
        if (composition && !ownsSelection(ctx, cookie)) {
            end(cookie); clear();
            if (key < L'!' || key > L'~') return S_FALSE;
        }
        if (!composition) {
            if (!key) { clear(); return S_FALSE; }
            ComPtr<ITfInsertAtSelection> insert;
            ComPtr<ITfRange> range;
            CHECK_HR(ctx->QueryInterface(IID_PPV_ARGS(&insert)));
            CHECK_HR(insert->InsertTextAtSelection(cookie, TF_IAS_QUERYONLY, nullptr, 0, &range));
            if (!range || privateInput(ctx,cookie,range.Get())) return S_FALSE;
            CHECK_HR(begin(ctx,cookie,range.Get()));
        }
        Channel::Reply reply;
        if (!channel.step(key, reply)) { DIAG(GetLastError()); end(cookie); clear(); return S_FALSE; }
        if (!reply.committed.empty() || reply.live.empty()) {
            HRESULT hr = replace(cookie, reply.committed);
            end(cookie);
            if (FAILED(hr) || reply.live.empty()) { clear(); return hr; }
            ComPtr<ITfInsertAtSelection> insert;
            ComPtr<ITfRange> next;
            CHECK_HR(ctx->QueryInterface(IID_PPV_ARGS(&insert)));
            CHECK_HR(insert->InsertTextAtSelection(cookie, TF_IAS_QUERYONLY, nullptr, 0, &next));
            CHECK_HR(begin(ctx, cookie, next.Get()));
        }
        HRESULT hr = replace(cookie, reply.live, reply.start, reply.length);
        if (FAILED(hr)) { end(cookie); clear(); return hr; }
        choosing = reply.choosing;
        pending = reply.pending;
        candidates.update(timer, std::move(reply.options), reply.selected);
        if (candidates.active()) position(cookie);
        if (pending || candidates.active()) SetTimer(timer, 1, pending ? 15 : 120, nullptr);
        else KillTimer(timer, 1);
        return S_OK;
    }

    wchar_t mapKey(WPARAM vk, LPARAM lp) {
        if (vk == VK_SHIFT || vk == VK_CONTROL || vk == VK_MENU) return Pass;
        if (GetKeyState(VK_CONTROL) < 0 || GetKeyState(VK_MENU) < 0 ||
            GetKeyState(VK_LWIN) < 0 || GetKeyState(VK_RWIN) < 0) return composition ? Flush : Pass;
        if (composition) {
            switch (vk) {
                case VK_BACK: return L'\b';
                case VK_TAB: return GetKeyState(VK_SHIFT) < 0 ? 5 : L'\t';
                case VK_LEFT: return choosing && GetKeyState(VK_SHIFT) >= 0 ? 6 : Flush;
                case VK_RIGHT: return choosing && GetKeyState(VK_SHIFT) >= 0 ? 7 : Flush;
                case VK_UP: return choosing && GetKeyState(VK_SHIFT) >= 0 ? 4 : Flush;
                case VK_DOWN: return choosing && GetKeyState(VK_SHIFT) >= 0 ? L' ' : Flush;
                case VK_ESCAPE: return L'\x1b';
                case VK_RETURN: return L'\r';
                case VK_SPACE: return GetKeyState(VK_SHIFT) < 0 ? 4 : L' ';
                case VK_F6: return 1;
                case VK_F7: return 2;
                case VK_F10: return 3;
            }
        }
        if (vk >= 'A' && vk <= 'Z')
            return static_cast<wchar_t>(vk + (GetKeyState(VK_SHIFT) < 0 ? 0 : L'a' - L'A'));
        BYTE keyboard[256]{};
        WCHAR text[8]{};
        if (vk != VK_PACKET && GetKeyboardState(keyboard) &&
            ToUnicode(static_cast<UINT>(vk), (lp >> 16) & 0xff, keyboard, text, ARRAYSIZE(text), 4) == 1 &&
            text[0] >= L'!' && text[0] <= L'~') return text[0];
        return composition ? Flush : Pass;
    }

    enum class ModeKey { None, Toggle, Japanese, English };
    static ModeKey modeKey(WPARAM vk, LPARAM lp) {
        if (GetKeyState(VK_CONTROL) < 0 || GetKeyState(VK_LWIN) < 0 || GetKeyState(VK_RWIN) < 0)
            return ModeKey::None;
        switch (vk) {
            case VK_KANJI: case VK_DBE_SBCSCHAR: case VK_DBE_DBCSCHAR: return ModeKey::Toggle;
            case VK_IME_ON: case VK_DBE_HIRAGANA: case VK_KANA: case VK_CONVERT: return ModeKey::Japanese;
            case VK_IME_OFF: case VK_DBE_ALPHANUMERIC: case VK_NONCONVERT: return ModeKey::English;
            case VK_OEM_3: // Alt + ` on a US keyboard
                if (GetKeyState(VK_MENU) < 0 && ((lp >> 16) & 0xff) == 0x29) return ModeKey::Toggle;
        }
        return ModeKey::None;
    }

    void setMode(bool enable) {
        if (japaneseMode == enable && !commitPending) return;
        // Commit like Enter (including a final n) before the host receives its first
        // English keystroke. No shortcut, space or punctuation is composed in that mode.
        if (!enable || commitPending) finish(L'\r');
        japaneseMode = enable;
        if (tray) tray->setMode(enable);
    }

    void open(bool enable) {
        setMode(enable);
        if (!openState) return;
        VARIANT mode{};
        mode.vt = VT_I4; mode.lVal = enable ? 1 : 0;
        openState->SetValue(client, &mode);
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
        else if (id == IID_ITfCompositionSink) *out = static_cast<ITfCompositionSink*>(this);
        else if (id == IID_ITfCompartmentEventSink) *out = static_cast<ITfCompartmentEventSink*>(this);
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
        if (!tm || manager || (flags & TF_TMAE_SECUREMODE)) return E_FAIL;
        ComPtr<ITfKeystrokeMgr> keys;
        CHECK_HR(tm->QueryInterface(IID_PPV_ARGS(&keys)));
        timer = CreateWindowExW(0, L"STATIC", nullptr, 0, 0,0,0,0, HWND_MESSAGE, nullptr, module, nullptr);
        if (!timer) return E_FAIL;
        SetWindowLongPtrW(timer, GWLP_USERDATA, reinterpret_cast<LONG_PTR>(this));
        SetWindowLongPtrW(timer, GWLP_WNDPROC, reinterpret_cast<LONG_PTR>(dispatch));
        client = id;
        manager = tm;
        HRESULT hr = keys->AdviseKeyEventSink(client, this, TRUE);
        if (FAILED(hr)) { Deactivate(); return hr; }
        registered = true;
        ComPtr<ITfCategoryMgr> categories;
        if (SUCCEEDED(CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&categories))))
            categories->RegisterGUID(targetId, &targetAtom);
        // Some text hosts provide keystrokes but no indicator surface.
        if (SUCCEEDED(manager.As(&bar))) {
            tray.Attach(new (std::nothrow) Tray);
            if (tray && FAILED(bar->AddItem(tray.Get()))) tray.Reset();
        }
        ComPtr<ITfCompartmentMgr> scopes;
        if (SUCCEEDED(manager.As(&scopes)) &&
            SUCCEEDED(scopes->GetCompartment(GUID_COMPARTMENT_KEYBOARD_OPENCLOSE, &openState)) &&
            SUCCEEDED(openState.As(&changes))) {
            changes->AdviseSink(IID_ITfCompartmentEventSink, static_cast<ITfCompartmentEventSink*>(this), &changeCookie);
        }
        OnChange(GUID_COMPARTMENT_KEYBOARD_OPENCLOSE);
        channel.warm();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Deactivate() override {
        if (changes && changeCookie != TF_INVALID_COOKIE) changes->UnadviseSink(changeCookie);
        changeCookie = TF_INVALID_COOKIE;
        changes.Reset();
        openState.Reset();
        finish(L'\r');
        japaneseMode = true;
        if (tray) bar->RemoveItem(tray.Get());
        tray.Reset();
        bar.Reset();
        ComPtr<ITfKeystrokeMgr> keys;
        if (registered && SUCCEEDED(manager.As(&keys))) keys->UnadviseKeyEventSink(client);
        registered = false;
        clear();
        if (timer) DestroyWindow(timer);
        timer = nullptr;
        manager.Reset();
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnCompositionTerminated(TfEditCookie cookie, ITfComposition* ended) override {
        if (composition.Get() == ended) { highlight(cookie, false); clear(); }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnChange(REFGUID id) override {
        if (id == GUID_COMPARTMENT_KEYBOARD_OPENCLOSE)
            setMode(flag(manager.Get(), id, true));
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnSetFocus(BOOL on) override {
        foreground = on != FALSE;
        if (!foreground) { candidates.hide(); finish(L'\r'); }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnTestKeyDown(ITfContext* ctx, WPARAM vk, LPARAM lp, BOOL* eaten) override {
        *eaten = !busy && canEdit(ctx) && (commitPending || modeKey(vk, lp) != ModeKey::None ||
            (japaneseMode && mapKey(vk, lp) != Pass));
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnKeyDown(ITfContext* ctx, WPARAM vk, LPARAM lp, BOOL* eaten) override {
        *eaten = FALSE;
        if (busy || !canEdit(ctx)) return S_OK;
        if (commitPending) {
            finish(L'\r');
            if (commitPending) return S_OK;
        }
        if (context && context.Get() != ctx) finish();
        auto mode = modeKey(vk, lp);
        if (mode != ModeKey::None) {
            if (!(lp & (1L << 30)))
                open(mode == ModeKey::Toggle ? !japaneseMode : mode == ModeKey::Japanese);
            *eaten = TRUE;
        } else if (japaneseMode) {
            wchar_t key = mapKey(vk, lp);
            if (key != Pass) *eaten = edit(ctx, key) == S_OK && key != Flush;
        }
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE OnTestKeyUp(ITfContext*,WPARAM,LPARAM,BOOL* eaten) override { *eaten = FALSE; return S_OK; }
    HRESULT STDMETHODCALLTYPE OnKeyUp(ITfContext*,WPARAM,LPARAM,BOOL* eaten) override { *eaten = FALSE; return S_OK; }
    HRESULT STDMETHODCALLTYPE OnPreservedKey(ITfContext*,REFGUID,BOOL* eaten) override { *eaten = FALSE; return S_OK; }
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
            auto tip = new Tip;
            HRESULT hr = tip->QueryInterface(id, out);
            tip->Release();
            return hr;
        } catch (...) { return E_OUTOFMEMORY; }
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override { objects += lock ? 1 : -1; return S_OK; }
};

STDAPI DllGetClassObject(REFCLSID clsid, REFIID id, void** out) {
    if (clsid != serviceId) return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = new (std::nothrow) Factory;
    if (!factory) return E_OUTOFMEMORY;
    HRESULT hr = factory->QueryInterface(id,out);
    factory->Release();
    return hr;
}
STDAPI DllCanUnloadNow() { return Ref::objects == 0 ? S_OK : S_FALSE; }
