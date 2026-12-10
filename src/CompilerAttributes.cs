// Unity's generated interop assemblies expose IL2CPP annotation classes under
// System.Runtime.CompilerServices. They do not have the CLR constructors needed
// by Roslyn. Keep correct private compiler annotations in this assembly.
namespace System.Runtime.CompilerServices
{
    [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = false)]
    internal sealed class NullableAttribute : System.Attribute
    {
        public readonly byte[] NullableFlags;
        public NullableAttribute(byte value) { NullableFlags = new[] { value }; }
        public NullableAttribute(byte[] value) { NullableFlags = value; }
    }
    [System.AttributeUsage(System.AttributeTargets.All, AllowMultiple = false)]
    internal sealed class NullableContextAttribute : System.Attribute
    {
        public readonly byte Flag;
        public NullableContextAttribute(byte value) { Flag = value; }
    }
}
