using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Refii.AndroidRuntime;

/// <summary>
/// Which Android input device each of Godot's joypads is. Godot numbers the controllers itself and does not say
/// which device it numbered, so the two are paired by name here, and two controllers of one name by the order
/// they came in: without that, two players with the same controller would feel each other's hits.
/// </summary>
/// <remarks>No Godot or Java here: this is the part the tests cover.</remarks>
public sealed class AndroidPadDevices
{
    /// <summary>How many letters of the name Godot keeps.</summary>
    private const int NameLetters = 16;

    private readonly Dictionary<int, int> _devices = new();

    /// <summary>The GUID Godot gives an Android controller of this name: its first 16 letters, a byte each, in hex.</summary>
    public static string GuidOf(string name)
    {
        var guid = new StringBuilder(NameLetters * 2);
        foreach (Rune letter in name.EnumerateRunes().Take(NameLetters))
        {
            guid.Append(((byte)letter.Value).ToString("x2"));
        }

        return guid.ToString();
    }

    /// <summary>The Android device <paramref name="joypad"/> is, or null while none was found for it.</summary>
    public int? DeviceOf(int joypad) => _devices.TryGetValue(joypad, out int device) ? device : null;

    /// <summary>Forgets a joypad that was disconnected, so its number can become another controller's.</summary>
    public void Release(int joypad) => _devices.Remove(joypad);

    /// <summary>
    /// Pairs the joypads that have no device yet. Both sides are taken lowest first, the order Godot hands out its
    /// numbers in, and a pair once made is kept: a controller that comes back has a new device but its old number.
    /// </summary>
    /// <param name="joypads">Godot's connected joypads and their GUIDs.</param>
    /// <param name="devices">Android's controllers and their names.</param>
    /// <returns>The joypads paired by this call.</returns>
    public IReadOnlyList<int> Pair(IEnumerable<(int Joypad, string Guid)> joypads, IEnumerable<(int Device, string Name)> devices)
    {
        var free = devices.Where(d => !_devices.ContainsValue(d.Device)).OrderBy(d => d.Device)
            .Select(d => (d.Device, Guid: GuidOf(d.Name))).ToList();
        var paired = new List<int>();
        foreach ((int joypad, string guid) in joypads.Where(j => !_devices.ContainsKey(j.Joypad)).OrderBy(j => j.Joypad))
        {
            int at = free.FindIndex(d => string.Equals(d.Guid, guid, StringComparison.OrdinalIgnoreCase));
            if (at < 0) continue;
            _devices[joypad] = free[at].Device;
            free.RemoveAt(at);
            paired.Add(joypad);
        }

        return paired;
    }
}
