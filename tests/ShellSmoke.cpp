#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <cstdio>
#include <string>

static const CLSID commandClsid = { 0x3d77a34f, 0x54a8, 0x4bb7, { 0xa6, 0x2f, 0x5b, 0x7d, 0xe7, 0x01, 0x47, 0x30 } };

int wmain(int argc, wchar_t** argv)
{
    if (argc != 4 && argc != 5) return 1;
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 2;
    HMODULE module = LoadLibraryW(argv[1]);
    if (!module) return 3;
    using GetClassObject = HRESULT (STDAPICALLTYPE*)(REFCLSID, REFIID, void**);
    auto getClassObject = reinterpret_cast<GetClassObject>(GetProcAddress(module, "DllGetClassObject"));
    if (!getClassObject) return 4;
    IClassFactory* factory = nullptr;
    if (FAILED(getClassObject(commandClsid, IID_IClassFactory, reinterpret_cast<void**>(&factory)))) return 5;
    IExplorerCommand* command = nullptr;
    if (FAILED(factory->CreateInstance(nullptr, IID_PPV_ARGS(&command)))) return 6;
    factory->Release();
    IShellItem* item = nullptr;
    if (FAILED(SHCreateItemFromParsingName(argv[2], nullptr, IID_PPV_ARGS(&item)))) return 7;
    IShellItemArray* array = nullptr;
    if (FAILED(SHCreateShellItemArrayFromShellItem(item, IID_PPV_ARGS(&array)))) return 8;
    EXPCMDSTATE state = ECS_HIDDEN;
    if (FAILED(command->GetState(array, FALSE, &state)) || state != ECS_ENABLED) return 6;
    LPWSTR title = nullptr;
    const wchar_t* expected = PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_SPANISH ? L"Convertir a" : L"Convert to";
    if (FAILED(command->GetTitle(array, &title)) || !title || std::wstring(title) != expected) return 7;
    CoTaskMemFree(title);
    EXPCMDFLAGS flags = ECF_DEFAULT;
    if (FAILED(command->GetFlags(&flags)) || (flags & ECF_HASSUBCOMMANDS) == 0) return 8;
    IEnumExplorerCommand* children = nullptr;
    if (FAILED(command->EnumSubCommands(&children)) || !children) return 9;
    std::wstring names;
    bool invoked = false;
    IExplorerCommand* child = nullptr;
    while (children->Next(1, &child, nullptr) == S_OK)
    {
        LPWSTR childTitle = nullptr;
        if (FAILED(child->GetTitle(array, &childTitle)) || !childTitle) return 10;
        if (!names.empty()) names += L",";
        names += childTitle;
        state = ECS_HIDDEN;
        if (FAILED(child->GetState(array, FALSE, &state)) || state != ECS_ENABLED) return 11;
        if (argc == 5 && std::wstring(childTitle) == argv[4])
        {
            auto result = child->Invoke(array, nullptr);
            if (FAILED(result)) { std::wprintf(L"Invoke failed: 0x%08X\n", static_cast<unsigned>(result)); return 13; }
            invoked = true;
        }
        CoTaskMemFree(childTitle);
        child->Release();
    }
    children->Release();
    if (names != argv[3]) return 12;
    if (argc == 5 && !invoked) return 14;
    array->Release();
    item->Release();
    command->Release();
    FreeLibrary(module);
    CoUninitialize();
    return 0;
}
