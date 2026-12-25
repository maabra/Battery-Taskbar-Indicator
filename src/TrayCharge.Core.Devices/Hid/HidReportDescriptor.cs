namespace TrayCharge.Core.Devices.Hid;

/// <summary>A top-level collection from a HID report descriptor, with the input report ids it owns.</summary>
public sealed record HidDescriptorCollection(int Index, HidCollectionCaps Caps, IReadOnlySet<byte> InputReportIds);

/// <summary>
/// Minimal HID report descriptor parser (USB HID 1.11, section 6.2.2). Windows splits an
/// interface into one device per top-level collection; Linux hidraw hands out the whole
/// interface plus this descriptor, so the split is recreated here.
/// </summary>
public static class HidReportDescriptor
{
    private enum Kind { Input, Output, Feature }

    private struct Globals
    {
        public ushort UsagePage;
        public uint ReportSize, ReportCount;
        public byte ReportId;
    }

    public static IReadOnlyList<HidDescriptorCollection> Parse(ReadOnlySpan<byte> d)
    {
        var result = new List<HidDescriptorCollection>();
        var bits = new Dictionary<(Kind, byte), long>();
        var globals = new Globals();
        var stack = new Stack<Globals>();
        ushort? localUsagePage = null;
        ushort collectionPage = 0;
        var depth = 0;

        for (var i = 0; i < d.Length;)
        {
            var prefix = d[i++];
            if (prefix == 0xFE) // long item: size byte, tag byte, data
            {
                if (i >= d.Length) break;
                i += 2 + d[i];
                continue;
            }

            var size = (prefix & 3) == 3 ? 4 : prefix & 3;
            if (i + size > d.Length) break; // truncated descriptor: keep what was complete
            uint value = 0;
            for (var b = 0; b < size; b++) value |= (uint)d[i + b] << (8 * b);
            i += size;

            switch (prefix & 0xFC)
            {
                case 0x04: globals.UsagePage = (ushort)value; break;
                case 0x74: globals.ReportSize = value; break;
                case 0x84: globals.ReportId = (byte)value; break;
                case 0x94: globals.ReportCount = value; break;
                case 0xA4: stack.Push(globals); break;
                case 0xB4: if (stack.Count > 0) globals = stack.Pop(); break;
                case 0x08: // Usage; a four-byte usage carries its own page
                    if (size == 4) localUsagePage ??= (ushort)(value >> 16);
                    break;
                case 0xA0: // Collection
                    if (depth++ == 0)
                    {
                        collectionPage = localUsagePage ?? globals.UsagePage;
                        bits.Clear();
                    }
                    localUsagePage = null;
                    break;
                case 0xC0: // End Collection
                    if (depth > 0 && --depth == 0) result.Add(Finish(result.Count, collectionPage, bits));
                    localUsagePage = null;
                    break;
                case 0x80: Add(Kind.Input); break;
                case 0x90: Add(Kind.Output); break;
                case 0xB0: Add(Kind.Feature); break;
            }

            void Add(Kind kind)
            {
                bits.TryGetValue((kind, globals.ReportId), out var have);
                bits[(kind, globals.ReportId)] = have + Math.Min((long)globals.ReportSize * globals.ReportCount, 1 << 20);
                localUsagePage = null;
            }
        }
        return result;
    }

    private static HidDescriptorCollection Finish(int index, ushort usagePage, Dictionary<(Kind Kind, byte Id), long> bits)
    {
        ushort Length(Kind kind)
        {
            var longest = bits.Where(b => b.Key.Kind == kind).Select(b => b.Value).DefaultIfEmpty(0).Max();
            return longest == 0 ? (ushort)0 : (ushort)Math.Min((longest + 7) / 8 + 1, ushort.MaxValue);
        }

        return new HidDescriptorCollection(index,
            new HidCollectionCaps(usagePage, Length(Kind.Input), Length(Kind.Output), Length(Kind.Feature)),
            bits.Keys.Where(k => k.Kind == Kind.Input).Select(k => k.Id).ToHashSet());
    }
}
