using System;
using System.IO;

namespace VMCReplaceAvatar.Configuration
{
    internal static class JsonFileDialog
    {
        internal static string Select(string name, bool save)
        {
            // VMC's convenience dialogs hardcode PNG as their default extension.
            var dialog = new WindowsDialogs.OpenFileName
            {
                structSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(WindowsDialogs.OpenFileName)),
                title = (save ? "Save " : "Load ") + name + " JSON",
                filter = name + " JSON (*.json)\0*.json\0\0",
                filterIndex = 1,
                defExt = "json",
                file = new string('\0', 1024),
                maxFile = 1024,
                // Explorer, no directory change, existing path, overwrite prompt / existing file.
                flags = 0x80000 | 0x8 | 0x800 | (save ? 0x2 : 0x1000)
            };
            if (!(save ? WindowsDialogs.GetSaveFileName(dialog) : WindowsDialogs.GetOpenFileName(dialog))) return null;
            string path = dialog.file.TrimEnd('\0');
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Select a .json file.");
            return path;
        }
    }
}