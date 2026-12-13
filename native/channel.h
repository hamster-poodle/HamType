#pragma once
#include "common.h"
#include <algorithm>

// Each composition gets its own message pipe. Check the server image before sending a key.
class Channel {
    HANDLE pipe = INVALID_HANDLE_VALUE;
    std::wstring name, engine, startup, owner, instance;
    ULONGLONG launched = 0;

    // A cold broker can still be starting when Space and the first arrow arrive.
    // Keep those keys in order without inserting command bytes into the document.
    static bool choice(wchar_t key) {
        return key == L' ' || key == L'\t' || (key >= 4 && key <= 7);
    }

    bool ensureConnected() {
        if (pipe != INVALID_HANDLE_VALUE) return true;
        pipe = CreateFileW(name.c_str(), GENERIC_READ | GENERIC_WRITE, 0, nullptr, OPEN_EXISTING,
                           FILE_FLAG_OVERLAPPED | SECURITY_SQOS_PRESENT | SECURITY_IDENTIFICATION, nullptr);
        if (pipe == INVALID_HANDLE_VALUE) return false;

        ULONG pid = 0;
        HANDLE process = GetNamedPipeServerProcessId(pipe, &pid)
            ? OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid) : nullptr;
        wchar_t image[32768];
        DWORD count = ARRAYSIZE(image);
        bool known = process && QueryFullProcessImageNameW(process, 0, image, &count)
            && _wcsicmp(image, engine.c_str()) == 0;
        if (process) CloseHandle(process);
        DWORD mode = PIPE_READMODE_MESSAGE;
        if (known && SetNamedPipeHandleState(pipe, &mode, nullptr, nullptr)) return true;
        close();
        return false;
    }

public:
    Channel() {
        DWORD session = 0;
        ProcessIdToSessionId(GetCurrentProcessId(), &session);
        engine = directory() + L"HamType.exe";
        // Separate the installed app from a portable copy and from a broker
        // left running by the previous install at the very same path.
        WIN32_FILE_ATTRIBUTE_DATA info{};
        GetFileAttributesExW(engine.c_str(), GetFileExInfoStandard, &info);
        const auto& stamp = info.ftLastWriteTime;
        const auto written = (static_cast<ULONGLONG>(stamp.dwHighDateTime) << 32) | stamp.dwLowDateTime;
        instance = std::to_wstring(std::hash<std::wstring>{}(engine + std::to_wstring(written)));
        auto endpoint = L"HamType.v3." + std::to_wstring(session) + L"." + instance;
        name = L"\\\\.\\pipe\\" + endpoint;
        owner = L"Local\\" + endpoint;
    }
    ~Channel() { close(); }
    void close() {
        startup.clear();
        if (pipe != INVALID_HANDLE_VALUE) CloseHandle(pipe);
        pipe = INVALID_HANDLE_VALUE;
    }

    void warm() {
        if (pipe != INVALID_HANDLE_VALUE || WaitNamedPipeW(name.c_str(), 1)) return;
        if (launched && GetTickCount64() - launched < 3000) return;
        launched = GetTickCount64();
        if (HANDLE existing = OpenMutexW(SYNCHRONIZE, FALSE, owner.c_str())) {
            CloseHandle(existing);
            return;
        }
        STARTUPINFOW start{sizeof(start)};
        PROCESS_INFORMATION info{};
        std::wstring command = L"\"" + engine + L"\" --engine " + instance + L" v3";
        if (CreateProcessW(engine.c_str(), command.data(), nullptr, nullptr, FALSE,
                CREATE_NO_WINDOW, nullptr, directory().c_str(), &start, &info)) {
            CloseHandle(info.hThread);
            CloseHandle(info.hProcess);
        }
    }

    struct Reply {
        bool pending = false, choosing = false;
        LONG start = 0, length = 0;
        std::wstring committed, live;
        int selected = 0;
        std::vector<std::wstring> options;
    };

    bool step(wchar_t key, Reply& result) {
        if (!ensureConnected()) {
            const auto error = GetLastError();
            if (error != ERROR_FILE_NOT_FOUND && error != ERROR_PIPE_BUSY) return false;
            if (!startup.empty() && GetTickCount64() - launched > 3000) return false;
            warm();
            if (key == L'\b' && !startup.empty()) {
                while (!startup.empty() && choice(startup.back())) startup.pop_back();
                if (!startup.empty()) startup.pop_back();
            }
            else if (key == L'\x1b') startup.clear();
            else if ((choice(key) || (key >= L'!' && key <= L'~')) && startup.size() < 254) startup += key;
            else if (key && key != L'\r') return false;
            for (auto c : startup) if (!choice(c)) result.live += c;
            if (key == L'\r') { result.committed.swap(result.live); startup.clear(); }
            result.choosing = !startup.empty() && choice(startup.back());
            result.pending = !startup.empty();
            return true;
        }
        // v3: flags, commit length, target start/length, live length, selection,
        // then the two texts and length-prefixed candidates. All units are UTF-16.
        wchar_t response[16384];
        DWORD bytes = 0;
        OVERLAPPED op{};
        op.hEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        if (!op.hEvent) return false;
        if (key || startup.empty()) startup += key;
        BOOL ok = TransactNamedPipe(pipe, startup.data(), static_cast<DWORD>(startup.size() * sizeof(wchar_t)),
                                    response, sizeof response, &bytes, &op);
        if (!ok && GetLastError() == ERROR_IO_PENDING) {
            // The first transaction can include Space buffered before the broker was ready.
            DWORD limit = std::any_of(startup.begin(), startup.end(),
                [](wchar_t c) { return choice(c) || c == L'\r'; }) ? 170 : 65;
            if (WaitForSingleObject(op.hEvent, limit) != WAIT_OBJECT_0) CancelIoEx(pipe, &op);
            ok = GetOverlappedResult(pipe, &op, &bytes, TRUE);
        }
        CloseHandle(op.hEvent);
        startup.clear();
        if (!ok || bytes < 12 || bytes % 2 || 6u + response[1] + response[4] > bytes / 2 ||
            response[2] + response[3] > response[4]) {
            close(); return false;
        }
        result.pending = (response[0] & 1) != 0;
        result.choosing = (response[0] & 2) != 0;
        result.start = response[2];
        result.length = response[3];
        result.selected = response[5];
        result.committed.assign(response + 6, response[1]);
        result.live.assign(response + 6 + response[1], response[4]);
        for (DWORD pos = 6u + response[1] + response[4]; pos < bytes / 2;) {
            DWORD length = response[pos++];
            if (!length || length > bytes / 2 - pos || result.options.size() >= 64) return false;
            result.options.emplace_back(response + pos, length);
            pos += length;
        }
        return result.options.empty() || (result.choosing && result.length &&
            static_cast<size_t>(result.selected) < result.options.size());
    }
};
