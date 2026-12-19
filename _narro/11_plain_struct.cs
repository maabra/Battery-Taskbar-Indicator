public struct Bar { public int Percent; }
public static class P { public static void Main() {
  Bar? f = new Bar();
  if (f is null) return;
  System.Console.WriteLine(f.Percent);
}}