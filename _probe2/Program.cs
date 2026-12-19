public readonly record struct Foo(int Percent, bool Charging)
{
    public bool IsSane => Percent is >= 0 and <= 100;
}

public static class Program
{
    public static void Main()
    {
        Foo? f = new(5, false);
        if (f is not { IsSane: true }) return;
        Console.WriteLine(f.Percent);
    }
}
