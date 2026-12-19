$asm = [System.Reflection.Assembly]::LoadFrom("C:\Users\Abra PC\.nuget\packages\avalonia\11.3.24\lib\net8.0\Avalonia.dll")
try { $types = $asm.GetTypes() } catch [System.Reflection.ReflectionTypeLoadException] { $types = $_.Exception.Types | Where-Object { $_ -ne $null } }
"total: " + $types.Count
$types | Where-Object { $_.Name -like "*Transparency*" } | ForEach-Object { $_.FullName }
