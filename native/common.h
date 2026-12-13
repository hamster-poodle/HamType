#pragma once
#define NOMINMAX
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <msctf.h>
#include <initguid.h>
#include <inputscope.h>
#include <wrl/client.h>
#include <atomic>
#include <string>
#include <string_view>
#include <vector>

using Microsoft::WRL::ComPtr;
// One identity for the reloadable host. Earlier monolithic services can stay
// cached by TSF even after a profile switch, so do not reuse their class.
inline constexpr GUID serviceId = {0xe17e1b94,0xb8f0,0x46a7,{0xbe,0x60,0x43,0x0b,0x03,0x7f,0x06,0xbb}};
inline constexpr GUID profileId = {0x37c551a1,0x6098,0x4693,{0x97,0x1a,0x23,0x66,0x30,0xbd,0xd0,0xc6}};
inline constexpr GUID targetId = {0x150b5d16,0xea5c,0x44c0,{0x88,0x3e,0x45,0xe6,0xa9,0x4c,0x83,0x64}};
inline constexpr LANGID japanese = 0x0411;
extern HMODULE module;

class Ref {
    std::atomic<ULONG> refs{1};
public:
    inline static std::atomic<long> objects{0};
protected:
    Ref() { ++objects; }
    virtual ~Ref() { --objects; }
    ULONG retain() { return ++refs; }
    ULONG release() {
        auto left = --refs;
        if (!left) delete this;
        return left;
    }
};

inline std::wstring modulePath() {
    wchar_t path[32768];
    DWORD n = GetModuleFileNameW(module, path, ARRAYSIZE(path));
    if (!n || n == ARRAYSIZE(path)) throw std::bad_alloc();
    return std::wstring(path, n);
}
inline std::wstring directory() {
    auto file = modulePath();
    return file.substr(0, file.find_last_of(L'\\') + 1);
}
#ifdef HAMTYPE_DIAGNOSTICS
#include <cstdio>
#define DIAG(hr) fprintf(stderr, "%s:%d 0x%lx\n", __FILE__, __LINE__, static_cast<unsigned long>(hr))
#else
#define DIAG(hr) ((void)0)
#endif
#define CHECK_HR(expr) do { const HRESULT result_ = (expr); if (FAILED(result_)) { DIAG(result_); return result_; } } while (false)
