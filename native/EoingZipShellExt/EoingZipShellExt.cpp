// EoingZipShellExt.cpp -- Windows 11 file Explorer context menu (IExplorerCommand)
//
// Purpose: show EoingZip in the Windows 11 primary context menu instead of
// behind "Show more options". Windows 11 only surfaces legacy shell verbs in
// the primary menu through a COM server that implements IExplorerCommand and
// is declared in a package manifest.
//
// Reference implementations used for the interface contract:
//   Windows SDK: um/ShObjIdl_core.h (IExplorerCommand)
//   7-Zip official source: CPP/7zip/UI/Explorer/MyExplorerCommand.h
//   Microsoft docs: integrate-packaged-app-with-file-explorer
//
// The heavy work (listing, extracting, compressing) is done by the main
// EoingZip.exe process. This module only builds the menu and forwards the
// selected paths. It never loads the archive engine.

#define WIN32_LEAN_AND_MEAN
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

// The COM class id. It must match the com:Class/@Id in Package.appxmanifest.
constexpr CLSID CLSID_EoingZipShellExt = {0x8E4C2A60, 0x3F1B, 0x4E7A,
                                          {0x9C, 0x2D, 0x5B, 0xA7, 0x10, 0x63, 0x4E, 0x21}};

// The install path is read from the registry key written by the installer so
// the menu keeps working after an update.
constexpr wchar_t kAppPathKey[] = L"Software\\EoingTools\\EoingZip\\InstallPath";

std::wstring GetInstallPath()
{
    HKEY key = nullptr;
    if (RegOpenKeyExW(HKEY_CURRENT_USER, kAppPathKey, 0, KEY_READ, &key) != ERROR_SUCCESS)
        return std::wstring();

    wchar_t buffer[MAX_PATH] = {};
    DWORD size = static_cast<DWORD>(sizeof(buffer));
    std::wstring result;
    if (RegQueryValueExW(key, L"Path", nullptr, nullptr,
                        reinterpret_cast<LPBYTE>(buffer), &size) == ERROR_SUCCESS)
        result = buffer;
    RegCloseKey(key);
    return result;
}

std::wstring GetAppExePath()
{
    const std::wstring folder = GetInstallPath();
    if (folder.empty()) return std::wstring();
    return folder + L"\\EoingZip.exe";
}

// SHStrDupW works on the active code page, not on wide strings.
// The shell expects wide strings, so the copy is done explicitly.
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

// An archive selection is opened, anything else is compressed.
bool HasArchive(const std::vector<std::wstring> &paths)
{
    return std::any_of(paths.begin(), paths.end(), IsArchiveFile);
}

// Writes the selected paths to a request file and asks the main app to handle
// it. A request file avoids the command line length limit and the quoting
// problems of paths with spaces, quotes or non-Latin characters.
void RequestAction(const wchar_t *mode, const std::vector<std::wstring> &paths)
{
    const std::wstring app = GetAppExePath();
    if (app.empty() || paths.empty()) return;

    wchar_t tempDir[MAX_PATH + 1] = {};
    if (!GetTempPathW(MAX_PATH + 1, tempDir)) return;

    const std::wstring requestFile =
        std::wstring(tempDir) + L"EoingZipRequest-" + std::to_wstring(GetCurrentProcessId()) + L".txt";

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

    DWORD written = 0;
    WriteFile(file, content.c_str(),
              static_cast<DWORD>(content.size() * sizeof(wchar_t)), &written, nullptr);
    CloseHandle(file);

    wchar_t arguments[64] = {};
    _snwprintf_s(arguments, 64, _TRUNCATE, L"--shell-request \"%s\"", requestFile.c_str());

    SHELLEXECUTEINFOW info = {};
    info.cbSize = sizeof(info);
    info.fMask = SEE_MASK_NOCLOSEPROCESS;
    info.lpVerb = L"open";
    info.lpFile = app.c_str();
    info.lpParameters = arguments;
    info.nShow = SW_SHOWNORMAL;

    ShellExecuteExW(&info);
}

// ---------------------------------------------------------------------------
// The command implementation
// ---------------------------------------------------------------------------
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

    ULONG STDMETHODCALLTYPE AddRef() override
    {
        return static_cast<ULONG>(InterlockedIncrement(&_ref));
    }

    ULONG STDMETHODCALLTYPE Release() override
    {
        const ULONG ref = static_cast<ULONG>(InterlockedDecrement(&_ref));
        if (ref == 0) delete this;
        return ref;
    }

    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray *items, LPWSTR *name) override
    {
        if (!name) return E_POINTER;
        const auto paths = CollectPaths(items);
        *name = DupWide(HasArchive(paths) ? L"어잉집으로 열기" : L"어잉집으로 압축하기");
        return *name ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray *items, LPWSTR *icon) override
    {
        if (!icon) return E_POINTER;
        const std::wstring app = GetAppExePath();
        *icon = DupWide((app + L",0").c_str());
        return *icon ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray *items, LPWSTR *tip) override
    {
        if (!tip) return E_POINTER;
        const auto paths = CollectPaths(items);
        *tip = DupWide(HasArchive(paths)
                            ? L"어잉집에서 압축파일 내용을 확인하고 풉니다."
                            : L"어잉집에서 새 압축파일을 만듭니다.");
        return *tip ? S_OK : E_OUTOFMEMORY;
    }

    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID *guid) override
    {
        if (!guid) return E_POINTER;
        *guid = CLSID_EoingZipShellExt;
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray *items, BOOL slow, EXPCMDSTATE *state) override
    {
        if (!state) return E_POINTER;
        *state = static_cast<EXPCMDSTATE>(0);

        const auto paths = CollectPaths(items);
        if (paths.empty()) return S_OK;

        *state = static_cast<EXPCMDSTATE>(*state | ECS_ENABLED);
        return S_OK;
    }

    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray *items, IBindCtx *ctx) override
    {
        const auto paths = CollectPaths(items);
        RequestAction(HasArchive(paths) ? L"extract" : L"compress", paths);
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
        return S_OK;
    }

private:
    LONG _ref = 1;
};

}  // namespace

// The standard COM class factory entry points. The shell looks them up by
// these exact names, so they are exported through the module definition file
// (the Windows SDK already declares these names, which prevents a plain
// redefinition in this translation unit).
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
