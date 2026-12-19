public class Bar { public int Percent = 5; }
public static class P { public static void Main() {
  Bar? c = new Bar();
  if (c is null) return;
  System.Console.WriteLine(c.Percent);
}}