using Godot;
using Refii.Core;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Refii.AndroidRuntime;

/// <summary>
/// A controller's own rumble motors on Android. Godot 4.7 accepts a joypad vibration there and drops it, so the
/// game asks Android itself, through Godot's JavaClassWrapper: no engine patch and no Java of our own.
/// </summary>
/// <remarks>
/// <para>Everything runs on the main thread, as JavaClassWrapper needs. Android's objects are looked up once when a
/// controller connects, and each strength's effect is kept, so a pulse in play is a single call.</para>
/// <para>A controller that Android reports no motors for, or that fails, is left alone: it still plays.</para>
/// </remarks>
public sealed class AndroidPadMotors : IJoypadMotors
{
    /// <summary>InputDevice.SOURCE_GAMEPAD and SOURCE_JOYSTICK: what Godot takes as a controller.</summary>
    private const int SourceGamepad = 0x401, SourceJoystick = 0x1000010;

    /// <summary>One controller: Android's manager of its motors, the motors' ids, and what it was last told.</summary>
    private sealed record Motors(GodotObject Manager, int[] Ids, AndroidPadPulse Pulse);

    private readonly AndroidPadDevices _devices = new();
    private readonly Dictionary<int, Motors> _motors = new();
    private readonly Dictionary<(int Strong, int Weak, int First, int Second), GodotObject> _effects = new();

    private AndroidPadMotors()
    {
    }

    /// <summary>Takes over the joypads' motors, or returns null off a phone, where Godot runs them.</summary>
    public static AndroidPadMotors? Install()
    {
        if (!Engine_Platform.IsAndroid || OS.GetName() != "Android") return null;
        var motors = new AndroidPadMotors();
        Input.JoyConnectionChanged += motors.OnJoyConnectionChanged;
        Engine_Joypads.Motors = motors;
        motors.FindMotors();
        return motors;
    }

    /// <summary>Stops everything and gives the motors back.</summary>
    public void Uninstall()
    {
        Input.JoyConnectionChanged -= OnJoyConnectionChanged;
        StopAll();
        if (ReferenceEquals(Engine_Joypads.Motors, this)) Engine_Joypads.Motors = null;
    }

    /// <inheritdoc/>
    public void Start(int joypad, float weak, float strong)
    {
        if (!_motors.TryGetValue(joypad, out Motors? motors)) return;
        motors.Pulse.Want(weak, strong);
        Tell(joypad, motors);
    }

    /// <inheritdoc/>
    public void Stop(int joypad) => Start(joypad, 0f, 0f);

    /// <summary>Stops every controller at once: the app is being left.</summary>
    public void StopAll()
    {
        foreach (int joypad in _motors.Keys.ToArray()) Stop(joypad);
    }

    /// <summary>Renews the running pulses. Called every frame; with no controller rumbling it does nothing.</summary>
    public void Tick()
    {
        if (_motors.Count == 0) return;
        foreach ((int joypad, Motors motors) in _motors)
        {
            // A failure drops the controller from the list being walked, so the walk ends there; the rest go on next frame.
            if (motors.Pulse.Running && !Tell(joypad, motors)) return;
        }
    }

    private void OnJoyConnectionChanged(long joypad, bool connected)
    {
        if (connected)
        {
            FindMotors();
            return;
        }

        _devices.Release((int)joypad);
        _motors.Remove((int)joypad);
    }

    /// <summary>Pairs new joypads with Android's devices and looks up their motors. Never throws: a controller without rumble still plays.</summary>
    private void FindMotors()
    {
        try
        {
            GodotObject devices = JavaClassWrapper.Wrap("android.view.InputDevice");
            var found = new Dictionary<int, GodotObject>();
            var names = new List<(int Device, string Name)>();
            foreach (int id in Java(devices, "getDeviceIds").AsInt32Array())
            {
                if (Java(devices, "getDevice", id).AsGodotObject() is not { } device ||
                    !(Java(device, "supportsSource", SourceGamepad).AsBool() || Java(device, "supportsSource", SourceJoystick).AsBool()))
                    continue;
                found[id] = device;
                names.Add((id, Java(device, "getName").AsString()));
            }

            foreach (int joypad in _devices.Pair(Input.GetConnectedJoypads().Select(j => (j, Input.GetJoyGuid(j))), names))
            {
                GodotObject manager = Java(found[_devices.DeviceOf(joypad)!.Value], "getVibratorManager").AsGodotObject();
                int[] ids = Java(manager, "getVibratorIds").AsInt32Array();
                if (ids.Length > 0) _motors[joypad] = new Motors(manager, ids, new AndroidPadPulse());
                GD.Print($"[input] joypad {joypad} has {ids.Length} rumble motor(s)");
            }
        }
        catch (Exception error)
        {
            GD.PushWarning("[input] controller rumble not found: " + error.Message);
        }
    }

    /// <summary>Makes the call the pulse asks for, if any. False when the controller failed and was given up on.</summary>
    private bool Tell(int joypad, Motors motors)
    {
        try
        {
            switch (motors.Pulse.Next(Time.GetTicksMsec()))
            {
                case AndroidPadPulse.Verdict.Pulse:
                    Java(motors.Manager, "vibrate", Effect(motors));
                    break;
                case AndroidPadPulse.Verdict.Stop:
                    Java(motors.Manager, "cancel");
                    break;
            }

            return true;
        }
        catch (Exception error)
        {
            _motors.Remove(joypad);
            GD.PushWarning($"[input] joypad {joypad} rumble stopped working: {error.Message}");
            return false;
        }
    }

    /// <summary>
    /// The pulse as Android's effect. Android lists a controller's heavy motor first and its light one second. They
    /// go in one effect, because a second one would replace the first. A controller with one motor gets the stronger.
    /// </summary>
    private GodotObject Effect(Motors motors)
    {
        int strong = motors.Pulse.Strong, weak = motors.Pulse.Weak, first = motors.Ids[0], second = -1;
        if (motors.Ids.Length > 1) second = motors.Ids[1];
        else (strong, weak) = (Math.Max(strong, weak), 0);

        if (_effects.TryGetValue((strong, weak, first, second), out GodotObject? kept)) return kept;
        GodotObject both = Java(JavaClassWrapper.Wrap("android.os.CombinedVibration"), "startParallel").AsGodotObject();
        if (strong > 0) Java(both, "addVibrator", first, OneShot(strong));
        if (weak > 0) Java(both, "addVibrator", second, OneShot(weak));
        return _effects[(strong, weak, first, second)] = Java(both, "combine").AsGodotObject();
    }

    private static GodotObject OneShot(int level) => Java(JavaClassWrapper.Wrap("android.os.VibrationEffect"), "createOneShot",
        (long)AndroidPadPulse.PulseMs, AndroidPadPulse.Amplitude(level)).AsGodotObject();

    /// <summary>Calls a Java method, turning a Java exception into a .NET one.</summary>
    private static Variant Java(GodotObject target, string method, params Variant[] arguments)
    {
        Variant result = target.Call(method, arguments);
        if (JavaClassWrapper.GetException() is { } exception)
            throw new InvalidOperationException($"{method}: {exception.Call("toString").AsString()}");
        return result;
    }
}
