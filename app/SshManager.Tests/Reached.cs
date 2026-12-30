using System.Reflection;

namespace SshManager.Window.Tests;

/// <summary>
/// Stands between the window and the invented PC and writes down what the window asks and orders. A check presses what a person would press,
/// so an order that no check brought has no way in the window, or nobody has tried it.
/// </summary>
public class Reached : DispatchProxy
{
    private static readonly HashSet<string> seen = [];
    private object real = null!;

    public static IDesk By(IDesk desk) => Between(desk);

    /// <summary>The invented PC of a window, with or without this between them.</summary>
    internal static Invented Behind(IDesk desk) => desk as Invented ?? (Invented)((Reached)(object)desk).real;

    private static T Between<T>(T real) where T : class
    {
        var made = Create<T, Reached>();
        ((Reached)(object)made).real = real;
        return made;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? arguments)
    {
        lock (seen) seen.Add(NameOf(method!));
        try
        {
            object? answer = method!.Invoke(real, arguments);
            return answer is IVisit visit ? Between(visit) : answer;
        }
        catch (TargetInvocationException error) when (error.InnerException is { } inner) { System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(inner); throw; }
    }

    // The desk has three orders with the name Change, for a server, a key and this PC. Each needs its own way.
    private static string NameOf(MethodInfo method) => method.DeclaringType!.Name + "." + method.Name + "(" + string.Join(",", method.GetParameters().Select(one => one.ParameterType.Name)) + ")";

    /// <summary>Everything that the window can ask and order.</summary>
    private static string[] Wanted => [.. new[] { typeof(IDesk), typeof(IKeyFiles), typeof(IVisit) }.SelectMany(one => one.GetMethods()).Select(NameOf).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>Checks that run in several parts each know a share, and app/wine.sh puts them together. One run with every check says it itself.</summary>
    public static int Report(string[] arguments)
    {
        string[] own;
        lock (seen) own = [.. seen.Order(StringComparer.Ordinal)];
        if (arguments.Any(one => one.Contains('/'))) { Console.WriteLine($"REACHED {string.Join(" ", own)}\nWANTED {string.Join(" ", Wanted)}"); return 0; }
        if (arguments.Length > 0) return 0;
        string[] never = [.. Wanted.Except(own)];
        foreach (string name in never) Console.WriteLine("NO WAY  " + name);
        return never.Length;
    }
}
