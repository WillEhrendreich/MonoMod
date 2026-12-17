// Canary: hooks a method through MonoMod.RuntimeDetour on whatever runtime this process runs on, then undoes it.
// Usage: net11-probe <expectedRuntimeMajor>. Exit 0 = ran on that runtime major AND hook + undo both behaved.
// The Fun.Build pipeline (ci-net11.fsx) runs it on .NET 10 and, via roll-forward, on the newest .NET 11 runtime.
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using MonoMod.Core.Platforms;
using MonoMod.RuntimeDetour;

Console.WriteLine($"runtime: {RuntimeInformation.FrameworkDescription}");
if (args is not [var expected] || Environment.Version.Major.ToString() != expected)
{
    Console.Error.WriteLine($"expected to run on .NET {args.FirstOrDefault() ?? "?"} but this is .NET {Environment.Version.Major}");
    return 3;
}

var target = typeof(Probe).GetMethod(nameof(Probe.Foo), BindingFlags.Public | BindingFlags.Static)!;
using (var hook = new Hook(target, new Func<int>(() => 42)))
{
    var hooked = Probe.Foo();
    Console.WriteLine($"hooked   Foo() = {hooked} (expect 42)");
    if (hooked != 42) return 1;
}

var undone = Probe.Foo();
Console.WriteLine($"unhooked Foo() = {undone} (expect 1)");
if (undone != 1) return 2;

// Instantiations over reference types share one native body, so both must resolve to it and not to their own stub.
// An instantiation over a value type has a body of its own.
foreach (var name in new[] { nameof(Probe.Generic0), nameof(Probe.Generic1), nameof(Probe.Generic2) })
{
    var overString = BodyOf(name, typeof(string));
    var overObject = BodyOf(name, typeof(object));
    var overInt = BodyOf(name, typeof(int));
    Console.WriteLine($"{name}: <string> 0x{overString:x}, <object> 0x{overObject:x} (expect equal), <int> 0x{overInt:x} (expect different)");
    if (overString != overObject) return 4;
    if (overInt == overString) return 5;
}

return 0;

static nint BodyOf(string name, Type argument)
{
    var method = typeof(Probe).GetMethod(name)!.MakeGenericMethod(argument);
    PlatformTriple.Current.Compile(method);
    return PlatformTriple.Current.GetNativeMethodBody(method);
}

public static class Probe
{
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static int Foo() => 1;

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Type Generic0<T>() => typeof(T);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Type Generic1<T>(T a) => typeof(T);

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static Type Generic2<T>(T a, T b) => typeof(T);
}
