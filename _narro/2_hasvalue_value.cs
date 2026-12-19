public readonly record struct Foo(int Percent);
public static class P { public static void Main() {
  Foo? f = new Foo(5);
  if (f.HasValue) System.Console.WriteLine(f.Value.Percent);
}}