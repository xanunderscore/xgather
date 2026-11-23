using FFXIVClientStructs.FFXIV.Client.UI;
using System;
using System.Text;
using System.Threading.Tasks;
using xgather.Utils;

namespace xgather;

public abstract partial class AutoTask
{
    protected async Task WaitAddon(string name, int checkFrequency = 1)
    {
        await WaitWhile(() => !Util.IsAddonReady(name), $"Addon{name}", checkFrequency);
    }

    protected async Task WaitSelectYes(int checkFrequency = 1)
    {
        await WaitAddon("SelectYesno", checkFrequency);
        unsafe
        {
            Util.GetAddonByName("SelectYesno")->FireCallbackInt(0);
        }
    }

    protected async Task WaitSelectString(byte[] textRaw, int checkFrequency = 1)
    {
        await WaitAddon("SelectString", checkFrequency);

        var x = Encoding.UTF8.GetString(textRaw);
        var data = textRaw.AsSpan();

        unsafe
        {
            var addon = (AddonSelectString*)Svc.GameGui.GetAddonByName("SelectString").Address;
            ErrorIf(addon == null, "SelectString disappeared!");

            var success = false;
            for (var i = 0; i < addon->PopupMenu.EntryCount; i++)
            {
                Svc.Log.Debug($"Comparing {addon->PopupMenu.EntryNames[i]} with {x}");
                if (MemoryExtensions.SequenceEqual(addon->PopupMenu.EntryNames[i].AsSpan(), data))
                {
                    addon->FireCallbackInt(i);
                    success = true;
                    break;
                }
            }

            ErrorIf(!success, "Unable to locate entry in SelectString window");
        }
    }

    protected async Task WaitSelectString(string sheetName, string key, int checkFrequency = 1)
    {
        var sheet = Svc.Data.Excel.GetSheet<Lumina.Excel.RawRow>(name: sheetName);
        ErrorIf(sheet == null, $"Unable to locate sheet {sheetName}");
        var k = Encoding.UTF8.GetBytes(key);
        foreach (var row in sheet)
        {
            if (MemoryExtensions.SequenceEqual(row.ReadStringColumn(0).Data.Span, k.AsSpan()))
            {
                await WaitSelectString(row.ReadStringColumn(1).Data.ToArray(), checkFrequency);
                return;
            }
        }

        Error($"Key {key} not found in sheet {sheetName}");
    }
}
