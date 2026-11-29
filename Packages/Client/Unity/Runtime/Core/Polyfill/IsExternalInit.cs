#if !NET5_0_OR_GREATER
namespace System.Runtime.CompilerServices
{
    // Unity 的 .NET Standard 2.1 没有这个类型，record / init 需要它。
    internal static class IsExternalInit { }
}
#endif
