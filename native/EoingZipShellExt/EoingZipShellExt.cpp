// EoingZipShellExt.cpp -- Windows 11 file Explorer context menu (IExplorerCommand)
//
// Shows "어잉집" in the Windows 11 primary context menu with Bandizip-style
// subcommands (여기에 풀기 / 알아서 풀기 / 폴더에 풀기 / 압축하기 등).

#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <shobjidl_core.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <shellapi.h>
#include <algorithm>
#include <cwctype>
#include <string>
#include <vector>

namespace {

// Must match com:Class/@Id in Package.appxmanifest.
constexpr CLSID CLSID_EoingZipShellExt = {0x8E4C2A60, 0x3F1B, 0x4E7A,
                                          {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}};

constexpr wchar_t kAppKey[] = L"Software\\EoingTools\\EoingZip";

std::wstring GetInstallPath()
{
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, kAppKey, 0, KEY_READ, &key) != ERROR_SUCCESS)
        return std::wstring();

    wchar_t buffer[MAX_PATH] = {};
    DWORD size = static_cast<DWORD>(sizeof(buffer));
    std::wstring result;
    if (RegQueryValueExW(key, L"InstallPath", nullptr, nullptr,
                         reinterpret_cast<LPBYTE>(buffer), &size) == ERROR_SUCCESS)
    {
        result = buffer;
    }
    RegCloseKey(key);
    return result;
}

std::wstring GetAppExePath()
{
    const std::wstring folder = GetInstallPath();
    if (folder.empty()) return std::wstring();
    return folder + L"\\EoingZip.exe";
}

wchar_t *DupWide(const wchar_t *text)
{
    if (!text) return nullptr;
    const size_t length = wcslen(text) + 1;
    auto *copy = static_cast<wchar_t *>(CoTaskMemAlloc(length * sizeof(wchar_t)));
    if (!copy) return nullptr;
    wcscpy(copy, text);
    return copy;
}

bool IsArchiveFile(const std::wstring &path)
{
    const size_t dot = path.find_last_of(L'.');
    if (dot == std::wstring::npos) return false;
    std::wstring ext = path.substr(dot);
    std::transform(ext.begin(), ext.end(), ext.begin(), [](wchar_t c) { return (wchar_t)::towlower(c); });
    return ext == L".zip" || ext == L".7z" || ext == L".rar" ||
           ext == L".tar" || ext == L".gz" || ext == L".bz2" || ext == L".xz";
}

std::vector<std::wstring> CollectPaths(IShellItemArray *items)
{
    std::vector<std::wstring> paths;
    if (!items) return paths;

    DWORD count = 0;
    if (FAILED(items->GetCount(&count))) return paths;

    for (DWORD i = 0; i < count; ++i)
    {
        IShellItem *item = nullptr;
        if (FAILED(items->GetItemAt(i, &item)) || !item) continue;

        wchar_t *displayName = nullptr;
        if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &displayName)) && displayName)
        {
            paths.emplace_back(displayName);
            CoTaskMemFree(displayName);
        }
        item->Release();
    }
    return paths;
}

bool HasArchive(const std::vector<std::wstring> &paths)
{
    return std::any_of(paths.begin(), paths.end(), IsArchiveFile);
}

void RequestAction(const wchar_t *mode, const std::vector<std::wstring> &paths)
{
    const std::wstring app = GetAppExePath();
    if (app.empty() || paths.empty()) return;

    wchar_t tempDir[MAX_PATH + 1] = {};
    if (!GetTempPathW(MAX_PATH + 1, tempDir)) return;

    const std::wstring requestFile =
        std::wstring(tempDir) + L"EoingZipRequest-" + std::to_wstring(GetCurrentProcessId()) + L"-" +
        std::to_wstring(GetTickCount64()) + L".txt";

    HANDLE file = CreateFileW(requestFile.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS,
                              FILE_ATTRIBUTE_TEMPORARY, nullptr);
    if (file == INVALID_HANDLE_VALUE) return;

    std::wstring content = mode;
    content += L"\n";
    for (size_t i = 0; i < paths.size(); ++i)
    {
        if (i) content += L"\n";
        content += paths[i];
    }

    int utf8Len = WideCharToMultiByte(CP_UTF8, 0, content.c_str(), static_cast<int>(content.size()),
                                      nullptr, 0, nullptr, nullptr);
    if (utf8Len > 0)
    {
        std::vector<char> utf8(static_cast<size_t>(utf8Len));
        WideCharToMultiByte(CP_UTF8, 0, content.c_str(), static_cast<int>(content.size()),
                            utf8.data(), utf8Len, nullptr, nullptr);
        DWORD written = 0;
        WriteFile(file, utf8.data(), static_cast<DWORD>(utf8.size()), &written, nullptr);
    }
    CloseHandle(file);

    wchar_t arguments[MAX_PATH + 64] = {};
    _snwprintf_s(arguments, MAX_PATH + 64, _TRUNCATE, L"--shell-request \"%s\"", requestFile.c_str());

    SHELLEXECUTEINFOW info = {};
    info.cbSize = sizeof(info);
    info.fMask = SEE_MASK_NOCLOSEPROCESS;
    info.lpVerb = L"open";
    info.lpFile = app.c_str();
    info.lpParameters = arguments;
    info.nShow = SW_SHOWNORMAL;

    ShellExecuteExW(&info);
    if (info.hProcess) CloseHandle(info.hProcess);
}

struct SubActionSpec
{
    const wchar_t *title;
    const wchar_t *mode;
    bool forArchive;
    GUID canonicalId;
};

constexpr SubActionSpec kSubActions[] = {
    {L"여기에 풀기", L"extract-here", true,
     {0x8E4C2A61, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}},
    {L"알아서 풀기", L"extract-smart", true,
     {0x8E4C2A62, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}},
    {L"파일명 폴더에 풀기", L"extract-folder", true,
     {0x8E4C2A63, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}},
    {L"어잉집으로 열기", L"extract", true,
     {0x8E4C2A64, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}},
    {L"여기에 ZIP으로 압축", L"compress-zip", false,
     {0x8E4C2A65, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}},
    {L"여기에 7z로 압축", L"compress-7z", false,
     {0x8E4C2A66, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}},
    {L"어잉집으로 압축하기...", L"compress", false,
     {0x8E4C2A67, 0x3F1B, 0x4E7A, {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}}}
};

class CSubCommand : public IExplorerCommand
{
public:
    explicit CSubCommand(const SubActionSpec &spec) : _spec(spec) {}

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IExplorerCommand)
        {
            *ppv = static_cast<IExplorerCommand *>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&_ref)); }

    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG ref = static_cast<ULONG>(InterlockedDecrement(&_ref));
        if (ref == 0) delete this;
        return ref;
    }

    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray *, LPWSTR *name) override
    {
        if (!name) return E_POINTER;
        *name = DupWide(_spec.title);
        return *name ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray *, LPWSTR *icon) override
    {
        if (!icon) return E_POINTER;
        const std::wstring app = GetAppExePath();
        *icon = DupWide((app + L",0").c_str());
        return *icon ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray *, LPWSTR *tip) override
    {
        if (!tip) return E_POINTER;
        *tip = DupWide(_spec.title);
        return *tip ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID *guid) override
    {
        if (!guid) return E_POINTER;
        *guid = _spec.canonicalId;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray *items, BOOL, EXPCMDSTATE *state) override
    {
        if (!state) return E_POINTER;
        const auto paths = CollectPaths(items);
        if (paths.empty())
        {
            *state = ECS_HIDDEN;
            return S_OK;
        }
        const bool isArc = HasArchive(paths);
        *state = (isArc == _spec.forArchive) ? ECS_ENABLED : ECS_HIDDEN;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray *items, IBindCtx *) override
    {
        const auto paths = CollectPaths(items);
        RequestAction(_spec.mode, paths);
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS *flags) override
    {
        if (!flags) return E_POINTER;
        *flags = ECF_DEFAULT;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand **enumerator) override
    {
        if (!enumerator) return E_POINTER;
        *enumerator = nullptr;
        return E_NOTIMPL;
    }

private:
    LONG _ref = 1;
    SubActionSpec _spec;
};

class CEnumSubCommands : public IEnumExplorerCommand
{
public:
    CEnumSubCommands() = default;

    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IEnumExplorerCommand)
        {
            *ppv = static_cast<IEnumExplorerCommand *>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&_ref)); }

    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG ref = static_cast<ULONG>(InterlockedDecrement(&_ref));
        if (ref == 0) delete this;
        return ref;
    }

    HRESULT STDMETHODCALLTYPE Next(ULONG celt, IExplorerCommand **pUICommand, ULONG *pceltFetched) override
    {
        if (!pUICommand) return E_POINTER;
        const size_t total = sizeof(kSubActions) / sizeof(kSubActions[0]);
        ULONG fetched = 0;

        while (fetched < celt && _index < total)
        {
            auto *cmd = new CSubCommand(kSubActions[_index]);
            cmd->AddRef();
            pUICommand[fetched] = cmd;
            cmd->Release();
            ++fetched;
            ++_index;
        }

        if (pceltFetched) *pceltFetched = fetched;
        return (fetched == celt) ? S_OK : S_FALSE;
    }

    HRESULT STDMETHODCALLTYPE Skip(ULONG celt) override
    {
        const size_t total = sizeof(kSubActions) / sizeof(kSubActions[0]);
        _index = std::min(total, _index + static_cast<size_t>(celt));
        return (_index < total) ? S_OK : S_FALSE;
    }

    HRESULT STDMETHODCALLTYPE Reset() override
    {
        _index = 0;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Clone(IEnumExplorerCommand **ppenum) override
    {
        if (!ppenum) return E_POINTER;
        auto *clone = new CEnumSubCommands();
        clone->_index = _index;
        *ppenum = clone;
        return S_OK;
    }

private:
    LONG _ref = 1;
    size_t _index = 0;
};

class CArchiveCommand : public IExplorerCommand
{
public:
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID riid, void **ppv) override
    {
        if (!ppv) return E_POINTER;
        if (riid == IID_IUnknown || riid == IID_IExplorerCommand)
        {
            *ppv = static_cast<IExplorerCommand *>(this);
            AddRef();
            return S_OK;
        }
        *ppv = nullptr;
        return E_NOINTERFACE;
    }

    ULONG STDMETHODCALLTYPE AddRef() override { return static_cast<ULONG>(InterlockedIncrement(&_ref)); }

    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG ref = static_cast<ULONG>(InterlockedDecrement(&_ref));
        if (ref == 0) delete this;
        return ref;
    }

    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray *, LPWSTR *name) override
    {
        if (!name) return E_POINTER;
        *name = DupWide(L"어잉집");
        return *name ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray *, LPWSTR *icon) override
    {
        if (!icon) return E_POINTER;
        const std::wstring app = GetAppExePath();
        *icon = DupWide((app + L",0").c_str());
        return *icon ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray *, LPWSTR *tip) override
    {
        if (!tip) return E_POINTER;
        *tip = DupWide(L"어잉집 압축/해제 메뉴");
        return *tip ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID *guid) override
    {
        if (!guid) return E_POINTER;
        *guid = CLSID_EoingZipShellExt;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray *items, BOOL, EXPCMDSTATE *state) override
    {
        if (!state) return E_POINTER;
        const auto paths = CollectPaths(items);
        *state = paths.empty() ? ECS_HIDDEN : ECS_ENABLED;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray *items, IBindCtx *) override
    {
        const auto paths = CollectPaths(items);
        RequestAction(HasArchive(paths) ? L"extract" : L"compress", paths);
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS *flags) override
    {
        if (!flags) return E_POINTER;
        *flags = ECF_HASSUBCOMMANDS;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand **enumerator) override
    {
        if (!enumerator) return E_POINTER;
        auto *e = new CEnumSubCommands();
        *enumerator = e;
        return S_OK;
    }

private:
    LONG _ref = 1;
};

}  // namespace

extern "C" HRESULT __stdcall EoingZipGetClassObject(REFCLSID clsid, REFIID iid, LPVOID *object)
{
    if (clsid != CLSID_EoingZipShellExt) return CLASS_E_CLASSNOTAVAILABLE;

    if (iid == IID_IUnknown || iid == IID_IExplorerCommand)
    {
        auto *command = new CArchiveCommand();
        command->AddRef();
        *object = command;
        return S_OK;
    }
    return E_NOINTERFACE;
}

extern "C" HRESULT __stdcall EoingZipCanUnloadNow() { return S_OK; }
