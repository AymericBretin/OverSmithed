using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace Radical
{
    public static class VitaControlHintCache
    {
        private const int MaxPaths = 64;
        private static readonly Dictionary<string, List<Entry>> Names =
            new Dictionary<string, List<Entry>>(StringComparer.Ordinal);
        private static int revision;

        static VitaControlHintCache()
        {
            InputSystem.onDeviceChange += OnDeviceChanged;
            InputSystem.onLayoutChange += OnLayoutChanged;
        }

        public static string Resolve(string path, InputDevice device, Func<string, InputDevice, string> original)
        {
            if (path == null)
                return original(path, device);

            // The original resolver also consults the current keyboard when the
            // requested device cannot resolve a keyboard path.
            var keyboard = Keyboard.current;
            List<Entry> entries;
            if (Names.TryGetValue(path, out entries))
            {
                foreach (var entry in entries)
                {
                    if (ReferenceEquals(entry.Device, device) && ReferenceEquals(entry.Keyboard, keyboard))
                        return entry.Name;
                }
            }

            int previousRevision = revision;
            var name = original(path, device);
            if (previousRevision != revision || !ReferenceEquals(keyboard, Keyboard.current))
                return name;

            if (entries == null)
            {
                if (Names.Count >= MaxPaths)
                    Names.Clear();
                entries = new List<Entry>();
                Names.Add(path, entries);
            }
            entries.Add(new Entry { Device = device, Keyboard = keyboard, Name = name });
            return name;
        }

        private static void OnDeviceChanged(InputDevice device, InputDeviceChange change)
        {
            Invalidate();
        }

        private static void OnLayoutChanged(string layout, InputControlLayoutChange change)
        {
            Invalidate();
        }

        private static void Invalidate()
        {
            ++revision;
            Names.Clear();
        }

        private sealed class Entry
        {
            public InputDevice Device;
            public Keyboard Keyboard;
            public string Name;
        }
    }
}
