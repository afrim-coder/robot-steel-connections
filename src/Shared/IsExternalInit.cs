// Compiler shim: C# records and init-only setters need this type, which .NET Standard 2.0
// and .NET Framework 4.8 do not ship. Linked into each project that targets one of them.
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}
