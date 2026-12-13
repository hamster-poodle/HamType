#include "common.h"

namespace {
const GUID* categories[] = { &GUID_TFCAT_TIP_KEYBOARD, &GUID_TFCAT_TIPCAP_INPUTMODECOMPARTMENT,
                             &GUID_TFCAT_TIPCAP_SYSTRAYSUPPORT, &GUID_TFCAT_DISPLAYATTRIBUTEPROVIDER };

std::wstring classPath() {
    wchar_t guid[40]{};
    StringFromGUID2(serviceId, guid, ARRAYSIZE(guid));
    return std::wstring(L"Software\\Classes\\CLSID\\") + guid;
}

HRESULT setString(const std::wstring& key, LPCWSTR name, const std::wstring& value) {
    auto err = RegSetKeyValueW(HKEY_LOCAL_MACHINE, key.c_str(), name, REG_SZ, value.c_str(),
                               static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
    return HRESULT_FROM_WIN32(err);
}

HRESULT changeProfile(bool install) {
    ComPtr<ITfInputProcessorProfiles> profiles;
    ComPtr<ITfCategoryMgr> cats;
    CHECK_HR(CoCreateInstance(CLSID_TF_InputProcessorProfiles, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&profiles)));
    CHECK_HR(CoCreateInstance(CLSID_TF_CategoryMgr, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&cats)));
    auto key = classPath();
    if (!install) {
        for (auto id : categories) cats->UnregisterCategory(serviceId, *id, serviceId);
        profiles->RemoveLanguageProfile(serviceId, japanese, profileId);
        HRESULT hr = profiles->Unregister(serviceId);
        LONG err = RegDeleteTreeW(HKEY_LOCAL_MACHINE, key.c_str());
        return err == ERROR_SUCCESS || err == ERROR_FILE_NOT_FOUND ? hr : HRESULT_FROM_WIN32(err);
    }
    const auto folder = directory();
    const auto icon = folder + L"HamTypeTip.dll";
    const auto com = key + L"\\InprocServer32";
    CHECK_HR(setString(key, nullptr, L"HamType"));
    CHECK_HR(setString(com, nullptr, folder + L"HamTypeTip.dll"));
    CHECK_HR(setString(com, L"ThreadingModel", L"Apartment"));
    CHECK_HR(profiles->Register(serviceId));
    CHECK_HR(profiles->AddLanguageProfile(serviceId, japanese, profileId,
        L"HamType", 7, icon.c_str(), static_cast<ULONG>(icon.size()), 0));
    for (auto id : categories) CHECK_HR(cats->RegisterCategory(serviceId, *id, serviceId));
    return profiles->EnableLanguageProfile(serviceId, japanese, profileId, TRUE);
}

HRESULT registration(bool install) {
    HRESULT init = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    if (FAILED(init) && init != RPC_E_CHANGED_MODE) return init;
    HRESULT hr;
    try { hr = changeProfile(install); }
    catch (...) { hr = E_FAIL; }
    if (SUCCEEDED(init)) CoUninitialize();
    return hr;
}
}
STDAPI DllRegisterServer() { return registration(true); }
STDAPI DllUnregisterServer() { return registration(false); }
