public static class P { public static void Main() {
  System.DateTime? d = System.DateTime.Now;
  if (d is null) return;
  System.Console.WriteLine(d.Year);
}}