using TrayCharge.Core.Devices;
VxeProtocol.VxeReading? r = null;
var x = r?.Percent;              // lifted access
Console.WriteLine(x);
if (r is { IsSane: true }) { var y = r.Percent; Console.WriteLine(y); }  // positive pattern
var z = r is not null ? r.Percent : 0;
Console.WriteLine(z);
