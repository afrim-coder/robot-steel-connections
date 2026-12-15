# Embeds a COM type library in the add-in DLL as the native resource TYPELIB #1.
# Robot's Add-in Manager takes a DLL path and reads this resource to find the add-in class.
# Writes only to the given DLL: it registers nothing and needs no administrator rights.
# Run with 64-bit Windows PowerShell 5.1 (.NET Framework):
#   powershell -NoProfile -ExecutionPolicy Bypass -File tools\embed-typelib.ps1 -Dll <path to SteelConnections.RobotAddIn.dll>
param([Parameter(Mandatory = $true)][string]$Dll)
$ErrorActionPreference = 'Stop'
$Dll = (Resolve-Path -LiteralPath $Dll).ProviderPath

Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

public class TlbSink : ITypeLibExporterNotifySink
{
    public void ReportEvent(ExporterEventKind kind, int code, string msg)
    { if (kind != ExporterEventKind.NOTIF_TYPECONVERTED) Console.WriteLine("  " + kind + ": " + msg); }
    public object ResolveRef(Assembly a)
    { throw new InvalidOperationException("Type library needs another assembly: " + a.FullName); }
}

public static class TlbTool
{
    [ComImport, Guid("00020406-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ICreateTypeLib
    {
        void CreateTypeInfo(string name, int kind, out IntPtr info);
        void SetName(string name);
        void SetVersion(short major, short minor);
        void SetGuid(ref Guid guid);
        void SetDocString(string doc);
        void SetHelpFileName(string file);
        void SetHelpContext(int ctx);
        void SetLcid(int lcid);
        void SetLibFlags(uint flags);
        void SaveAllChanges();
    }
    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void LoadTypeLibEx(string file, int regkind, out ITypeLib lib);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr BeginUpdateResource(string file, bool deleteExisting);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool UpdateResource(IntPtr h, string type, IntPtr name, ushort lang, byte[] data, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool EndUpdateResource(IntPtr h, bool discard);

    public static void Export(string dll, string tlb)
    {
        // Load from bytes so the DLL is not locked when the resource is written.
        string dir = Path.GetDirectoryName(dll);
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string p = Path.Combine(dir, new AssemblyName(e.Name).Name + ".dll");
            return File.Exists(p) ? Assembly.Load(File.ReadAllBytes(p)) : null;
        };
        Assembly asm = Assembly.Load(File.ReadAllBytes(dll));
        object lib = new TypeLibConverter().ConvertAssemblyToTypeLib(asm, tlb, TypeLibExporterFlags.None, new TlbSink());
        ((ICreateTypeLib)lib).SaveAllChanges();
        Marshal.FinalReleaseComObject(lib);
    }

    public static void Embed(string dll, byte[] tlb)
    {
        IntPtr h = BeginUpdateResource(dll, false);
        if (h == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
        bool ok = UpdateResource(h, "TYPELIB", (IntPtr)1, 0, tlb, tlb.Length);
        int err = Marshal.GetLastWin32Error();
        if (!EndUpdateResource(h, !ok) && ok) throw new System.ComponentModel.Win32Exception();
        if (!ok) throw new System.ComponentModel.Win32Exception(err);
    }

    public static void Describe(string file)
    {
        ITypeLib lib; LoadTypeLibEx(file, 2 /* REGKIND_NONE */, out lib);
        for (int i = 0; i < lib.GetTypeInfoCount(); i++)
        {
            ITypeInfo ti; lib.GetTypeInfo(i, out ti);
            string name, doc, help; int ctx; ti.GetDocumentation(-1, out name, out doc, out ctx, out help);
            IntPtr p; ti.GetTypeAttr(out p);
            var a = (System.Runtime.InteropServices.ComTypes.TYPEATTR)Marshal.PtrToStructure(p, typeof(System.Runtime.InteropServices.ComTypes.TYPEATTR));
            Console.WriteLine("  {0} {1} {2} [{3}]", a.typekind, name, a.guid, a.wTypeFlags);
            if (a.typekind == System.Runtime.InteropServices.ComTypes.TYPEKIND.TKIND_COCLASS)
                for (int j = 0; j < a.cImplTypes; j++)
                {
                    int href; ti.GetRefTypeOfImplType(j, out href); ITypeInfo r; ti.GetRefTypeInfo(href, out r);
                    string rn; r.GetDocumentation(-1, out rn, out doc, out ctx, out help);
                    System.Runtime.InteropServices.ComTypes.IMPLTYPEFLAGS f; ti.GetImplTypeFlags(j, out f);
                    Console.WriteLine("      implements {0} [{1}]", rn, f);
                }
            ti.ReleaseTypeAttr(p);
        }
        Marshal.FinalReleaseComObject(lib);
    }
}
'@

$tlb = Join-Path ([IO.Path]::GetTempPath()) ("addin-" + [Guid]::NewGuid().ToString('N') + '.tlb')
try {
    [TlbTool]::Export($Dll, $tlb)
    [TlbTool]::Embed($Dll, [IO.File]::ReadAllBytes($tlb))
    "Type library embedded in $Dll. Types Robot can see:"
    [TlbTool]::Describe($Dll)
} finally {
    if (Test-Path -LiteralPath $tlb) { Remove-Item -LiteralPath $tlb }
}
