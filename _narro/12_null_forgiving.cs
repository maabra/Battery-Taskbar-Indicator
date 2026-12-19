public readonly record struct Foo(int Percent);
public static class P { public static void Main() {
  Foo? f = new Foo(5);
  if (f is null) return;
  System.Console.WriteLine(f!.Percent);
}}