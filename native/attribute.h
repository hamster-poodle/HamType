#pragma once
#include "common.h"

// Chromium collapses the visible composition selection to a caret. Publish a
// standard TSF display attribute so such hosts also draw the entire target.
class TargetAttribute final : public ITfDisplayAttributeInfo, private Ref {
public:
    ULONG STDMETHODCALLTYPE AddRef() override { return retain(); }
    ULONG STDMETHODCALLTYPE Release() override { return release(); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != IID_IUnknown && id != IID_ITfDisplayAttributeInfo) return E_NOINTERFACE;
        *out = static_cast<ITfDisplayAttributeInfo*>(this); AddRef(); return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetGUID(GUID* id) override {
        if (!id) return E_POINTER;
        *id = targetId;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetDescription(BSTR* text) override {
        if (!text) return E_POINTER;
        *text = SysAllocString(L"HamType · 選択中の文節");
        return *text ? S_OK : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE GetAttributeInfo(TF_DISPLAYATTRIBUTE* attr) override {
        if (!attr) return E_POINTER;
        *attr = {};
        attr->crText.type = attr->crBk.type = TF_CT_COLORREF;
        attr->crText.cr = GetSysColor(COLOR_HIGHLIGHTTEXT);
        attr->crBk.cr = GetSysColor(COLOR_HIGHLIGHT);
        attr->lsStyle = TF_LS_SOLID;
        attr->fBoldLine = TRUE;
        attr->bAttr = TF_ATTR_TARGET_CONVERTED;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE SetAttributeInfo(const TF_DISPLAYATTRIBUTE*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE Reset() override { return S_OK; }
};

class AttributeEnum final : public IEnumTfDisplayAttributeInfo, private Ref {
    bool done = false;
public:
    ULONG STDMETHODCALLTYPE AddRef() override { return retain(); }
    ULONG STDMETHODCALLTYPE Release() override { return release(); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != IID_IUnknown && id != IID_IEnumTfDisplayAttributeInfo) return E_NOINTERFACE;
        *out = static_cast<IEnumTfDisplayAttributeInfo*>(this); AddRef(); return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Clone(IEnumTfDisplayAttributeInfo** out) override {
        if (!out) return E_POINTER;
        auto copy = new (std::nothrow) AttributeEnum;
        if (copy) copy->done = done;
        *out = copy;
        return copy ? S_OK : E_OUTOFMEMORY;
    }
    HRESULT STDMETHODCALLTYPE Next(ULONG count, ITfDisplayAttributeInfo** out, ULONG* fetched) override {
        if (fetched) *fetched = 0;
        if (!count) return S_OK;
        if (!out) return E_POINTER;
        if (done) return S_FALSE;
        *out = new (std::nothrow) TargetAttribute;
        if (!*out) return E_OUTOFMEMORY;
        if (fetched) *fetched = 1;
        done = true;
        return count == 1 ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Reset() override { done = false; return S_OK; }
    HRESULT STDMETHODCALLTYPE Skip(ULONG count) override {
        if (!count) return S_OK;
        bool exact = !done && count == 1;
        done = true;
        return exact ? S_OK : S_FALSE;
    }
};
