public static class P { public static void Main() {
  int? i = 5;
  if (i is null) return;
  System.Console.WriteLine(i.Value);
}}