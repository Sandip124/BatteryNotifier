using System.Runtime.InteropServices;

// Windows: without this, a DLL with the same name next to the app loads before the system one.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
