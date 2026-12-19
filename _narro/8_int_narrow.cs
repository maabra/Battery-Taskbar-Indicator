public static class P { public static void Main() {
  int? i = 5;
  if (i is null) return;
  int y = i;
  System.Console.WriteLine(y);
}}