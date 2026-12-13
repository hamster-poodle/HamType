#pragma once
#include "common.h"

// ABI of the long-lived TSF host. No CRT objects cross the DLL boundary.
// A different ABI must use a different factory export.
struct InputV1 : ITfKeyEventSink {
    virtual HRESULT STDMETHODCALLTYPE Attach(ITfThreadMgr*, TfClientId, BOOL japaneseMode) = 0;
    virtual void STDMETHODCALLTYPE Detach() = 0;
    virtual BOOL STDMETHODCALLTYPE Idle() = 0;
    virtual BOOL STDMETHODCALLTYPE Japanese() = 0;
};

using CreateInputV1 = HRESULT (WINAPI*)(InputV1**);
using CanUnloadInput = HRESULT (WINAPI*)();
