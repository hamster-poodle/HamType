#pragma once
#include "common.h"
#include <algorithm>
#include <memory>

// Each composition gets its own message pipe. Check the server image before sending a key.
class Channel {
    HANDLE pipe = INVALID_HANDLE_VALUE;
    HANDLE starting = nullptr;
    std::wstring name, engine, owner, instance;
    std::wstring queued, committed;

    // The pipe, both buffers and OVERLAPPED outlive the TSF edit lock. Only
    // unsent keys can enter the next message (the broker reads 512 bytes).
    struct Transfer {
        HANDLE done = CreateEventW(nullptr, TRUE, FALSE, nullptr);
        OVERLAPPED op{};
        bool active = false;
        wchar_t keys[256], response[16384];
        ~Transfer() { if (done) CloseHandle(done); }

        bool start(HANDLE pipe, std::wstring& queue) {
            if (!done) return false;
            auto count = std::min(queue.size(), std::size(keys));
            queue.copy(keys, count);
            queue.erase(0, count);
            op = {};
            op.hEvent = done;
            DWORD bytes;
            active = TransactNamedPipe(pipe, keys, static_cast<DWORD>(count * sizeof(wchar_t)),
                                       response, sizeof response, &bytes, &op) || GetLastError() == ERROR_IO_PENDING;
            return active;
        }
        bool acknowledging() const { return active && (keys[0] == L'\x0e' || keys[0] == L'\x0f'); }
    };
    std::unique_ptr<Transfer> io;

    bool running() const {
        if (starting && WaitForSingleObject(starting, 0) == WAIT_TIMEOUT) return true;
        HANDLE existing = OpenMutexW(SYNCHRONIZE, FALSE, owner.c_str());
        if (!existing) return false;
        CloseHandle(existing);
        return true;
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
        if (known && SetNamedPipeHandleState(pipe, &mode, nullptr, nullptr)) {
            if (starting) { CloseHandle(starting); starting = nullptr; }
            return true;
        }
        close();
        SetLastError(ERROR_ACCESS_DENIED);
        return false;
    }

public:
    Channel() {
        DWORD session = 0;
        ProcessIdToSessionId(GetCurrentProcessId(), &session);
        engine = directory() + L"HamType.exe";
        // Each installation gets a unique module name, even on a rollback.
        // An existing composition keeps its original pipe.
        instance = std::to_wstring(std::hash<std::wstring>{}(modulePath()));
        auto endpoint = L"HamType.v3." + std::to_wstring(session) + L"." + instance;
        name = L"\\\\.\\pipe\\" + endpoint;
        owner = L"Local\\" + endpoint;
    }
    ~Channel() {
        close();
        if (starting) CloseHandle(starting);
    }
    void close() {
        if (io && io->active) {
            // Discarding this composition is the only cancellation boundary.
            // Drain completion before freeing the storage, even if cancel raced it.
            DWORD bytes;
            CancelIoEx(pipe, &io->op);
            GetOverlappedResult(pipe, &io->op, &bytes, TRUE);
        }
        io.reset();
        queued.clear();
        committed.clear();
        if (pipe != INVALID_HANDLE_VALUE) CloseHandle(pipe);
        pipe = INVALID_HANDLE_VALUE;
    }

    bool warm(bool launch = true) {
        // A slow process may not even have created its mutex yet. Never
        // launch a second copy or expire its input based on elapsed time.
        if (pipe != INVALID_HANDLE_VALUE || WaitNamedPipeW(name.c_str(), NMPWAIT_NOWAIT) || running()) return true;
        if (!launch) return false;
        if (starting) { CloseHandle(starting); starting = nullptr; }
        STARTUPINFOW start{sizeof(start)};
        PROCESS_INFORMATION info{};
        std::wstring command = L"\"" + engine + L"\" --engine " + instance + L" v3";
        if (CreateProcessW(engine.c_str(), command.data(), nullptr, nullptr, FALSE,
                CREATE_NO_WINDOW, nullptr, directory().c_str(), &start, &info)) {
            CloseHandle(info.hThread);
            starting = info.hProcess;
            return true;
        }
        return false;
    }

    struct Reply {
        bool waiting = false; // No new broker frame yet; keep the current display.
        bool pending = false, choosing = false, submitted = false, passVertical = false;
        bool corrected = false, liveCorrected = false;
        LONG start = 0, length = 0;
        std::wstring committed, live;
        int selected = 0;
        std::vector<std::wstring> options;
    };

    static constexpr wchar_t Up = L'\x10', Down = L'\x11';
    static constexpr wchar_t ExtendLeft = L'\x12', ExtendRight = L'\x13';
    static bool choice(wchar_t key) {
        return key == L' ' || key == L'\t' || (key >= 4 && key <= 7) || (key >= Up && key <= ExtendRight) ||
            (key >= 0x100 && key <= 0x13f);
    }
    bool waiting() const { return !queued.empty() || (io && io->active); }
    bool hasCommit() const { return !committed.empty(); }
    bool ready() const {
        if (pipe == INVALID_HANDLE_VALUE) return WaitNamedPipeW(name.c_str(), NMPWAIT_NOWAIT) || !running();
        return !io || !io->active || WaitForSingleObject(io->done, 0) != WAIT_TIMEOUT;
    }

private:
    bool decode(DWORD bytes, Reply& result) {
        // v3: flags, commit length, target start/length, live length, selection,
        // then the two texts and length-prefixed candidates. All units are UTF-16.
        const auto& response = io->response;
        if (bytes < 12 || bytes % 2 || 6u + response[1] + response[4] > bytes / 2 ||
            response[2] + response[3] > response[4]) return false;
        result.pending = (response[0] & 1) != 0;
        result.choosing = (response[0] & 2) != 0;
        result.corrected = (response[0] & 4) != 0;
        result.liveCorrected = (response[0] & 8) != 0;
        result.submitted = (response[0] & 16) != 0;
        result.passVertical = (response[0] & 32) != 0;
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

public:
    bool step(wchar_t key, Reply& result, bool converting = false) {
        // IME-off has no later poll. Share its existing commit budget across
        // the previous reply, any queued typing and the final release.
        const auto deadline = key == L'\f' ? GetTickCount64() + 260 : 0;
        if (!ensureConnected() && !(deadline && GetLastError() == ERROR_PIPE_BUSY &&
                WaitNamedPipeW(name.c_str(), 260) && ensureConnected())) {
            const auto error = GetLastError();
            if (error != ERROR_PIPE_BUSY && (error != ERROR_FILE_NOT_FOUND || !warm(queued.empty())))
                return false;
            if (key == L'\b') {
                while (!queued.empty() && choice(queued.back())) queued.pop_back();
                if (!queued.empty()) queued.pop_back();
            } else if (key) queued += key;
            result.waiting = !queued.empty();
            return true;
        }
        if (!io) io = std::make_unique<Transfer>();
        // An explicit first conversion of a still-scoring sentence and
        // Enter have their own Composer budgets. Navigation and typing get
        // just one frame; a timer or a key behind a slow call never waits.
        DWORD wait = 0;
        if (key && key != L'\x1b' && !waiting()) wait = key == L'\r' ? 260 : converting ? 120 : 15;
        // A timer resumes the outstanding request. Only send Poll when the
        // broker has replied Pending, never to retry a key or an acknowledgement.
        if (key || !waiting() || (queued.empty() && io->acknowledging())) queued += key;
        for (;;) {
            if (!io->active && !io->start(pipe, queued)) return false;
            if (deadline) {
                auto now = GetTickCount64();
                wait = now < deadline ? static_cast<DWORD>(deadline - now) : 0;
            }
            if (WaitForSingleObject(io->done, wait) == WAIT_TIMEOUT) {
                result.waiting = true;
                return true;
            }
            DWORD bytes;
            if (!GetOverlappedResult(pipe, &io->op, &bytes, FALSE)) return false;
            io->active = false;
            if (!decode(bytes, result)) return false;
            if (queued.empty()) {
                result.committed.insert(0, committed);
                committed.clear();
                return true;
            }
            // Don't paint an old live frame over newer typing. Keep any
            // sealed prefix until all preceding input has its reply.
            committed += result.committed;
            result = {};
            wait = 0;
        }
    }

    // Only acknowledge text the host actually accepted. No disk I/O in this round trip.
    void confirm(bool includeLive = false) {
        Reply unused;
        if (pipe != INVALID_HANDLE_VALUE && !waiting()) step(includeLive ? L'\x0f' : L'\x0e', unused);
    }
};
