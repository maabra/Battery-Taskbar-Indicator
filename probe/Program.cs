using System.Reflection;
using TrayCharge.Core.Devices;
var asm = typeof(VxeProtocol).Assembly;
Console.WriteLine("Core.Devices asm: " + asm.Location);
var t = asm.GetType("TrayCharge.Core.Devices.VxeProtocol");
Console.WriteLine("VxeProtocol: " + t);
foreach (var nt in t!.GetNestedTypes())
{
    Console.WriteLine(" nested: " + nt.FullName);
    foreach (var m in nt.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        Console.WriteLine("   " + m);
}
var mre = typeof(ManualResetEvent);
Console.WriteLine("ManualResetEvent: " + mre.AssemblyQualifiedName + " @ " + mre.Assembly.Location);
var h = mre.GetProperty("Handle");
Console.WriteLine("Handle prop: " + h);
Console.WriteLine("Wait methods: " + string.Join(", ", mre.GetMethods().Where(m=>m.Name=="Wait").Select(m=>m.ToString())));
Console.WriteLine("runtime: " + RuntimeInformation.FrameworkDescription);
