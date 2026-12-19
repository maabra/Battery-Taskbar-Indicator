using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

var path = args[0];
using var fs = File.OpenRead(path);
using var pe = new PEReader(fs);
var md = pe.GetMetadataReader();
foreach (var th in md.TypeDefinitions)
{
    var td = md.GetTypeDefinition(th);
    var name = md.GetString(td.Name);
    var ns = md.GetString(td.Namespace);
    if (!name.Contains("VxeReading") && !name.Contains("VxeProtocol")) continue;
    Console.WriteLine($"TYPE {ns}.{name} attrs={td.Attributes}");
    foreach (var mh in td.GetMethods())
    {
        var m = md.GetMethodDefinition(mh);
        Console.WriteLine($"  METHOD {md.GetString(m.Name)}");
    }
    foreach (var ph in td.GetProperties())
    {
        var p = md.GetPropertyDefinition(ph);
        Console.WriteLine($"  PROP {md.GetString(p.Name)}");
    }
}
