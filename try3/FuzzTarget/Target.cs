// Target.cs — FuzzTarget project (gets instrumented by sharpfuzz)
// Contains ONLY Run() — no static initializers, no Harmony, no setup code.
// All setup happens in TerrariaFuzzer/Initializer.cs (not instrumented).
// The harness calls FuzzTarget.SetTarget() once before Fuzzer.Run(),
// then calls FuzzTarget.Run() per iteration inside Fuzzer.Run().

using System;
using System.IO;
using System.Reflection;
using System.Text;

public static class FuzzTarget
{
    // Set once by the harness (Initializer.cs) before Fuzzer.Run()
    // Using object to avoid referencing Terraria types directly here
    public static MethodInfo   LoadMethod;
    public static Type         PfdType;

    // Called once per AFL++ iteration — this method IS instrumented.
    // Coverage flows through LoadPlayerFromStream -> Deserialize.
    public static void Run(byte[] data)
    {
        if (data == null || data.Length < 4) return;
        if (LoadMethod == null || PfdType == null) return;

        object pfd = System.Runtime.CompilerServices
            .RuntimeHelpers.GetUninitializedObject(PfdType);

        SetField(pfd, "_path",        "fuzz.plr");
        SetField(pfd, "_isCloudSave", false);

        object[] parameters = { pfd, data, (byte[])null };

        try
        {
            LoadMethod.Invoke(null, parameters);
        }
        catch (TargetInvocationException tex)
        {
            var inner = tex.InnerException;
            if (inner is EndOfStreamException)     return;
            if (inner is IOException)              return;
            if (inner is FormatException)          return;
            if (inner is InvalidDataException)     return;
            if (inner is OverflowException)        return;
            if (inner is ArgumentException)        return;
            if (inner is DecoderFallbackException) return;
            // Interesting — let AFL++ see these
            if (inner is OutOfMemoryException)     throw inner;
            if (inner is NullReferenceException)   throw inner;
            if (inner is IndexOutOfRangeException) throw inner;
            if (inner is AccessViolationException) throw inner;
        }
        catch { }
    }

    static void SetField(object obj, string name, object value)
    {
        obj?.GetType()
           .GetField(name,
               BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
           ?.SetValue(obj, value);
    }
}
