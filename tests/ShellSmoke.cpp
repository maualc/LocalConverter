#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shlobj.h>
#include <shobjidl.h>
#include <string>

static const CLSID commandClsid = { 0x3d77a34f, 0x54a8, 0x4bb7, { 0xa6, 0x2f, 0x5b, 0x7d, 0xe7, 0x01, 0x47, 0x30 } };

int wmain(int argc, wchar_t** argv)
{
    if (argc != 2) return 1;
    if (FAILED(CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED))) return 2;
    IExplorerCommand* command = nullptr;
    if (FAILED(CoCreateInstance(commandClsid, nullptr, CLSCTX_INPROC_SERVER, IID_PPV_ARGS(&command)))) return 3;
    IShellItem* item = nullptr;
    if (FAILED(SHCreateItemFromParsingName(argv[1], nullptr, IID_PPV_ARGS(&item)))) return 4;
    IShellItemArray* array = nullptr;
    if (FAILED(SHCreateShellItemArrayFromShellItem(item, IID_PPV_ARGS(&array)))) return 5;
    EXPCMDSTATE state = ECS_HIDDEN;
    if (FAILED(command->GetState(array, FALSE, &state)) || state != ECS_ENABLED) return 6;
    LPWSTR title = nullptr;
    const wchar_t* expected = PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_SPANISH ? L"Convertir a…" : L"Convert to…";
    if (FAILED(command->GetTitle(array, &title)) || !title || std::wstring(title) != expected) return 7;
    CoTaskMemFree(title);
    array->Release();
    item->Release();
    command->Release();
    CoUninitialize();
    return 0;
}
