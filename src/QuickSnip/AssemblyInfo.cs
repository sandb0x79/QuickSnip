using System.Runtime.InteropServices;
using System.Windows;

// Native DLLs resolve from System32 only, never from the exe folder or the working directory.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
[assembly: ThemeInfo(
    ResourceDictionaryLocation.None,
    ResourceDictionaryLocation.SourceAssembly)]
