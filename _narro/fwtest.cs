using System;
public static class P { public static void Main() {
  DateTime? d = DateTime.Now;
  if (d is null) return;
  Console.WriteLine(d.Year);
}}
