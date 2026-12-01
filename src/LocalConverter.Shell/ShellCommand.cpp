#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shobjidl.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <strsafe.h>
#include <string>
#include <vector>
#include <filesystem>
#include <algorithm>
#include <utility>
#include <fstream>
#include <map>
#include <set>

#pragma comment(lib, "ole32.lib")
#pragma comment(lib, "shlwapi.lib")

static HMODULE moduleHandle;
static long objectCount = 0;
static const CLSID commandClsid = { 0x3d77a34f, 0x54a8, 0x4bb7, { 0xa6, 0x2f, 0x5b, 0x7d, 0xe7, 0x01, 0x47, 0x30 } };
static const wchar_t* clsidText = L"{3D77A34F-54A8-4BB7-A62F-5B7DE7014730}";

static bool spanishUi() { return PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_SPANISH; }
static const wchar_t* commandTitle() { return spanishUi() ? L"Convertir a" : L"Convert to"; }
static const wchar_t* commandTip() { return spanishUi() ? L"Convertir archivos con LocalConverter" : L"Convert files with LocalConverter"; }

static std::wstring modulePath()
{
    wchar_t buffer[32768]{};
    GetModuleFileNameW(moduleHandle, buffer, _countof(buffer));
    return buffer;
}

static std::filesystem::path appExecutablePath()
{
    return std::filesystem::path(modulePath()).parent_path().parent_path() / L"LocalConverter.App.exe";
}

static std::wstring toUpperWide(const std::string& ascii)
{
    std::wstring result;
    result.reserve(ascii.size());
    for (unsigned char c : ascii)
        result += static_cast<wchar_t>(c >= 'a' && c <= 'z' ? c - 'a' + 'A' : c);
    return result;
}

static std::wstring toWide(const std::string& ascii)
{
    return std::wstring(ascii.begin(), ascii.end());
}

struct CatalogData
{
    std::map<std::wstring, std::vector<std::string>> routes;
    std::vector<std::string> orderedTargets;
};

static const CatalogData& catalog()
{
    static const auto data = []
    {
        CatalogData result;
        std::set<std::string> seenTargets;
        auto path = std::filesystem::path(modulePath()).parent_path().parent_path() / L"conversion-formats.txt";
        std::ifstream file(path);
        std::string line;
        while (std::getline(file, line))
        {
            while (!line.empty() && (line.back() == '\r' || line.back() == ' ' || line.back() == '\t'))
                line.pop_back();
            if (line.empty() || line[0] == '#') continue;
            auto first = line.find('|');
            auto second = line.find('|', first == std::string::npos ? first : first + 1);
            if (first == std::string::npos || second == std::string::npos) continue;
            auto extension = line.substr(0, first);
            if (extension.empty() || extension[0] != '.') continue;
            auto targetList = line.substr(second + 1);
            std::vector<std::string> targets;
            size_t pos = 0;
            while (pos < targetList.size())
            {
                auto comma = targetList.find(',', pos);
                auto token = comma == std::string::npos ? targetList.substr(pos) : targetList.substr(pos, comma - pos);
                while (!token.empty() && (token.back() == ' ' || token.back() == '\r' || token.back() == '\t')) token.pop_back();
                if (!token.empty())
                {
                    targets.push_back(token);
                    if (seenTargets.insert(token).second)
                        result.orderedTargets.push_back(token);
                }
                if (comma == std::string::npos) break;
                pos = comma + 1;
            }
            if (!targets.empty())
                result.routes[toWide(extension)] = std::move(targets);
        }
        return result;
    }();
    return data;
}

static bool eligible(const std::wstring& path, const std::string& target)
{
    auto ext = std::filesystem::path(path).extension().wstring();
    std::transform(ext.begin(), ext.end(), ext.begin(), towlower);
    const auto& routes = catalog().routes;
    auto route = routes.find(ext);
    if (route == routes.end()) return false;
    return std::find(route->second.begin(), route->second.end(), target) != route->second.end();
}

static std::vector<std::wstring> forTarget(const std::vector<std::wstring>& paths, const std::string& target)
{
    std::vector<std::wstring> filtered;
    for (const auto& path : paths) if (eligible(path, target)) filtered.push_back(path);
    return filtered;
}

static bool supported(const std::wstring& path)
{
    auto ext = std::filesystem::path(path).extension().wstring();
    std::transform(ext.begin(), ext.end(), ext.begin(), towlower);
    const auto& routes = catalog().routes;
    return routes.find(ext) != routes.end();
}

static std::vector<std::wstring> selectedPaths(IShellItemArray* items)
{
    std::vector<std::wstring> paths;
    if (!items) return paths;
    DWORD count = 0;
    if (FAILED(items->GetCount(&count))) return paths;
    for (DWORD i = 0; i < count; ++i)
    {
        IShellItem* item = nullptr;
        if (FAILED(items->GetItemAt(i, &item))) continue;
        PWSTR value = nullptr;
        if (SUCCEEDED(item->GetDisplayName(SIGDN_FILESYSPATH, &value)) && value)
        {
            if (supported(value)) paths.emplace_back(value);
            CoTaskMemFree(value);
        }
        item->Release();
    }
    return paths;
}

static std::string utf8(const std::wstring& value)
{
    int size = WideCharToMultiByte(CP_UTF8, 0, value.c_str(), static_cast<int>(value.size()), nullptr, 0, nullptr, nullptr);
    std::string result(size, '\0');
    WideCharToMultiByte(CP_UTF8, 0, value.c_str(), static_cast<int>(value.size()), result.data(), size, nullptr, nullptr);
    return result;
}

static std::string jsonString(const std::wstring& value)
{
    std::string result = "\"";
    for (unsigned char c : utf8(value))
    {
        if (c == '"' || c == '\\') { result += '\\'; result += c; }
        else if (c < 0x20)
        {
            char encoded[7];
            StringCchPrintfA(encoded, _countof(encoded), "\\u%04x", c);
            result += encoded;
        }
        else result += c;
    }
    result += '"';
    return result;
}

static HRESULT launch(const std::vector<std::wstring>& paths, const std::string& target)
{
    if (paths.empty()) return E_INVALIDARG;
    wchar_t appData[32768]{};
    DWORD length = GetEnvironmentVariableW(L"LOCALAPPDATA", appData, _countof(appData));
    if (!length || length >= _countof(appData)) return E_FAIL;
    auto dir = std::filesystem::path(appData) / L"LocalConverter" / L"Selections";
    std::error_code error;
    std::filesystem::create_directories(dir, error);
    if (error) return HRESULT_FROM_WIN32(error.value());

    GUID id;
    if (FAILED(CoCreateGuid(&id))) return E_FAIL;
    wchar_t idText[40]{};
    StringFromGUID2(id, idText, _countof(idText));
    auto selectionPath = dir / (std::wstring(idText) + L".json");
    std::string json = "[";
    for (size_t i = 0; i < paths.size(); ++i)
    {
        if (i) json += ',';
        json += jsonString(paths[i]);
    }
    json += ']';
    HANDLE file = CreateFileW(selectionPath.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_NEW, FILE_ATTRIBUTE_NORMAL, nullptr);
    if (file == INVALID_HANDLE_VALUE) return HRESULT_FROM_WIN32(GetLastError());
    DWORD written = 0;
    BOOL writeOk = WriteFile(file, json.data(), static_cast<DWORD>(json.size()), &written, nullptr);
    CloseHandle(file);
    if (!writeOk || written != json.size()) { DeleteFileW(selectionPath.c_str()); return E_FAIL; }

    auto app = appExecutablePath();
    if (!std::filesystem::exists(app)) { DeleteFileW(selectionPath.c_str()); return HRESULT_FROM_WIN32(ERROR_FILE_NOT_FOUND); }
    std::wstring commandLine = L"\"" + app.wstring() + L"\" --convert-selection-file \"" + selectionPath.wstring() + L"\" --target " + toWide(target);
    STARTUPINFOW startup{ sizeof(startup) };
    PROCESS_INFORMATION process{};
    BOOL started = CreateProcessW(app.c_str(), commandLine.data(), nullptr, nullptr, FALSE, CREATE_NO_WINDOW, nullptr, nullptr, &startup, &process);
    if (!started) { auto code = GetLastError(); DeleteFileW(selectionPath.c_str()); return HRESULT_FROM_WIN32(code); }
    CloseHandle(process.hThread);
    CloseHandle(process.hProcess);
    return S_OK;
}

class SubCommand final : public IExplorerCommand
{
    long refs = 1;
    std::string target;
    unsigned char ordinal;
    std::vector<std::wstring> paths;
public:
    SubCommand(std::string value, unsigned char index, const std::vector<std::wstring>& selected)
        : target(std::move(value)), ordinal(index), paths(selected) { InterlockedIncrement(&objectCount); }
    ~SubCommand() { InterlockedDecrement(&objectCount); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != IID_IUnknown && id != IID_IExplorerCommand) return E_NOINTERFACE;
        *out = static_cast<IExplorerCommand*>(this);
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override { auto count = InterlockedDecrement(&refs); if (!count) delete this; return count; }
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray*, LPWSTR* title) override { return SHStrDupW(toUpperWide(target).c_str(), title); }
    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*, LPWSTR* icon) override { if (icon) *icon = nullptr; return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*, LPWSTR* tip) override { if (tip) *tip = nullptr; return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* id) override
    {
        if (!id) return E_POINTER;
        *id = commandClsid;
        id->Data4[7] = static_cast<unsigned char>(id->Data4[7] + ordinal + 1);
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        if (!state) return E_POINTER;
        *state = forTarget(items ? selectedPaths(items) : paths, target).empty() ? ECS_HIDDEN : ECS_ENABLED;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray* items, IBindCtx*) override
    {
        return launch(forTarget(items ? selectedPaths(items) : paths, target), target);
    }
    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags) override { if (!flags) return E_POINTER; *flags = ECF_DEFAULT; return S_OK; }
    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** commands) override { if (commands) *commands = nullptr; return E_NOTIMPL; }
};

class SubCommandEnumerator final : public IEnumExplorerCommand
{
    long refs = 1;
    std::vector<std::string> targets;
    std::vector<std::wstring> paths;
    size_t index = 0;
public:
    SubCommandEnumerator(std::vector<std::string> values, const std::vector<std::wstring>& selected)
        : targets(std::move(values)), paths(selected) { InterlockedIncrement(&objectCount); }
    ~SubCommandEnumerator() { InterlockedDecrement(&objectCount); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id != IID_IUnknown && id != IID_IEnumExplorerCommand) return E_NOINTERFACE;
        *out = static_cast<IEnumExplorerCommand*>(this);
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override { auto count = InterlockedDecrement(&refs); if (!count) delete this; return count; }
    HRESULT STDMETHODCALLTYPE Next(ULONG count, IExplorerCommand** commands, ULONG* fetched) override
    {
        if (!commands || (!fetched && count != 1)) return E_POINTER;
        if (fetched) *fetched = 0;
        ULONG produced = 0;
        while (produced < count && index < targets.size())
        {
            commands[produced++] = new SubCommand(targets[index], static_cast<unsigned char>(index), paths);
            ++index;
        }
        if (fetched) *fetched = produced;
        return produced == count ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Skip(ULONG count) override
    {
        auto remaining = targets.size() - index;
        index += std::min<size_t>(count, remaining);
        return count <= remaining ? S_OK : S_FALSE;
    }
    HRESULT STDMETHODCALLTYPE Reset() override { index = 0; return S_OK; }
    HRESULT STDMETHODCALLTYPE Clone(IEnumExplorerCommand** result) override
    {
        if (!result) return E_POINTER;
        auto copy = new SubCommandEnumerator(targets, paths);
        copy->index = index;
        *result = copy;
        return S_OK;
    }
};

class Command final : public IExplorerCommand
{
    long refs = 1;
    std::vector<std::wstring> currentPaths;
public:
    Command() { InterlockedIncrement(&objectCount); }
    ~Command() { InterlockedDecrement(&objectCount); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id == IID_IUnknown || id == IID_IExplorerCommand) *out = static_cast<IExplorerCommand*>(this);
        else return E_NOINTERFACE;
        AddRef();
        return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override { auto count = InterlockedDecrement(&refs); if (!count) delete this; return count; }
    HRESULT STDMETHODCALLTYPE GetTitle(IShellItemArray* items, LPWSTR* title) override
    {
        if (items) currentPaths = selectedPaths(items);
        return SHStrDupW(commandTitle(), title);
    }
    HRESULT STDMETHODCALLTYPE GetIcon(IShellItemArray*, LPWSTR* icon) override
    {
        if (!icon) return E_POINTER;
        auto app = appExecutablePath();
        if (!std::filesystem::exists(app)) { *icon = nullptr; return E_NOTIMPL; }
        auto location = app.wstring() + L",0";
        return SHStrDupW(location.c_str(), icon);
    }
    HRESULT STDMETHODCALLTYPE GetToolTip(IShellItemArray*, LPWSTR* tip) override { return SHStrDupW(commandTip(), tip); }
    HRESULT STDMETHODCALLTYPE GetCanonicalName(GUID* id) override { if (!id) return E_POINTER; *id = commandClsid; return S_OK; }
    HRESULT STDMETHODCALLTYPE GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override
    {
        if (!state) return E_POINTER;
        if (items) currentPaths = selectedPaths(items);
        *state = currentPaths.empty() ? ECS_HIDDEN : ECS_ENABLED;
        return S_OK;
    }
    HRESULT STDMETHODCALLTYPE Invoke(IShellItemArray*, IBindCtx*) override { return E_NOTIMPL; }
    HRESULT STDMETHODCALLTYPE GetFlags(EXPCMDFLAGS* flags) override { if (!flags) return E_POINTER; *flags = ECF_HASSUBCOMMANDS; return S_OK; }
    HRESULT STDMETHODCALLTYPE EnumSubCommands(IEnumExplorerCommand** commands) override
    {
        if (!commands) return E_POINTER;
        std::vector<std::string> targets;
        if (currentPaths.size() == 1)
        {
            auto ext = std::filesystem::path(currentPaths[0]).extension().wstring();
            std::transform(ext.begin(), ext.end(), ext.begin(), towlower);
            auto route = catalog().routes.find(ext);
            if (route != catalog().routes.end()) targets = route->second;
        }
        else
        {
            for (const auto& target : catalog().orderedTargets)
                if (currentPaths.empty() || !forTarget(currentPaths, target).empty()) targets.push_back(target);
        }
        *commands = new SubCommandEnumerator(std::move(targets), currentPaths);
        return S_OK;
    }
};

class Factory final : public IClassFactory
{
    long refs = 1;
public:
    Factory() { InterlockedIncrement(&objectCount); }
    ~Factory() { InterlockedDecrement(&objectCount); }
    HRESULT STDMETHODCALLTYPE QueryInterface(REFIID id, void** out) override
    {
        if (!out) return E_POINTER;
        *out = nullptr;
        if (id == IID_IUnknown || id == IID_IClassFactory) *out = static_cast<IClassFactory*>(this);
        else return E_NOINTERFACE;
        AddRef(); return S_OK;
    }
    ULONG STDMETHODCALLTYPE AddRef() override { return InterlockedIncrement(&refs); }
    ULONG STDMETHODCALLTYPE Release() override { auto count = InterlockedDecrement(&refs); if (!count) delete this; return count; }
    HRESULT STDMETHODCALLTYPE CreateInstance(IUnknown* outer, REFIID id, void** out) override
    {
        if (outer) return CLASS_E_NOAGGREGATION;
        auto command = new Command;
        auto result = command->QueryInterface(id, out);
        command->Release();
        return result;
    }
    HRESULT STDMETHODCALLTYPE LockServer(BOOL lock) override { InterlockedExchangeAdd(&objectCount, lock ? 1 : -1); return S_OK; }
};

extern "C" BOOL WINAPI DllMain(HMODULE module, DWORD reason, LPVOID)
{
    if (reason == DLL_PROCESS_ATTACH) { moduleHandle = module; DisableThreadLibraryCalls(module); }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID id, void** out)
{
    if (clsid != commandClsid) return CLASS_E_CLASSNOTAVAILABLE;
    auto factory = new Factory;
    auto result = factory->QueryInterface(id, out);
    factory->Release();
    return result;
}

STDAPI DllCanUnloadNow() { return objectCount == 0 ? S_OK : S_FALSE; }

static HRESULT setString(HKEY root, const std::wstring& path, const wchar_t* name, const std::wstring& value)
{
    HKEY key;
    auto code = RegCreateKeyExW(root, path.c_str(), 0, nullptr, 0, KEY_SET_VALUE, nullptr, &key, nullptr);
    if (code != ERROR_SUCCESS) return HRESULT_FROM_WIN32(code);
    code = RegSetValueExW(key, name, 0, REG_SZ, reinterpret_cast<const BYTE*>(value.c_str()), static_cast<DWORD>((value.size() + 1) * sizeof(wchar_t)));
    RegCloseKey(key);
    return HRESULT_FROM_WIN32(code);
}

extern "C" __declspec(dllexport) HRESULT __stdcall DllRegisterServer()
{
    std::wstring base = L"Software\\Classes\\CLSID\\" + std::wstring(clsidText);
    HRESULT result = setString(HKEY_CURRENT_USER, base, nullptr, L"LocalConverter Shell Command");
    if (FAILED(result)) return result;
    result = setString(HKEY_CURRENT_USER, base + L"\\InprocServer32", nullptr, modulePath());
    if (FAILED(result)) return result;
    result = setString(HKEY_CURRENT_USER, base + L"\\InprocServer32", L"ThreadingModel", L"Apartment");
    if (FAILED(result)) return result;
    auto icon = appExecutablePath().wstring() + L",0";
    for (const auto& [extension, targets] : catalog().routes)
    {
        std::wstring key = L"Software\\Classes\\SystemFileAssociations\\" + extension + L"\\shell\\LocalConverter";
        result = setString(HKEY_CURRENT_USER, key, L"MUIVerb", commandTitle());
        if (FAILED(result)) return result;
        result = setString(HKEY_CURRENT_USER, key, L"Icon", icon);
        if (FAILED(result)) return result;
        result = setString(HKEY_CURRENT_USER, key, L"ExplorerCommandHandler", clsidText);
        if (FAILED(result)) return result;
        result = setString(HKEY_CURRENT_USER, key, L"MultiSelectModel", L"Player");
        if (FAILED(result)) return result;
    }
    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
    return S_OK;
}

extern "C" __declspec(dllexport) HRESULT __stdcall DllUnregisterServer()
{
    for (const auto& [extension, targets] : catalog().routes)
    {
        std::wstring key = L"Software\\Classes\\SystemFileAssociations\\" + extension + L"\\shell\\LocalConverter";
        RegDeleteTreeW(HKEY_CURRENT_USER, key.c_str());
    }
    std::wstring base = L"Software\\Classes\\CLSID\\" + std::wstring(clsidText);
    RegDeleteTreeW(HKEY_CURRENT_USER, base.c_str());
    SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, nullptr, nullptr);
    return S_OK;
}
