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
inline constexpr GUID serviceId = {0x30eebbf2,0xc632,0x4fd5,{0x95,0xd4,0x6d,0x35,0x95,0x7a,0x0e,0x2d}};
inline constexpr GUID profileId = {0x21d17ed5,0x715b,0x455e,{0x85,0x67,0xc9,0x76,0xf0,0x55,0x34,0x76}};
inline constexpr GUID targetId = {0xdd807af2,0x27b3,0x41b1,{0x98,0x6c,0xe5,0x44,0xb5,0x73,0x37,0xab}};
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

inline std::wstring directory() {
    wchar_t path[32768];
    DWORD n = GetModuleFileNameW(module, path, ARRAYSIZE(path));
    std::wstring file(path, n);
    return file.substr(0, file.find_last_of(L'\\') + 1);
}
#ifdef HAMTYPE_DIAGNOSTICS
#include <cstdio>
#define DIAG(hr) fprintf(stderr, "%s:%d 0x%lx\n", __FILE__, __LINE__, static_cast<unsigned long>(hr))
#else
#define DIAG(hr) ((void)0)
#endif
#define CHECK_HR(expr) do { const HRESULT result_ = (expr); if (FAILED(result_)) { DIAG(result_); return result_; } } while (false)
