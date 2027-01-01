using System;

namespace Refii.AndroidRuntime;

/// <summary>
/// One controller's two motors as pulses that end by themselves. The game says "run until I say stop"; if the
/// app hangs or is put away in between, nobody says stop, and a controller would buzz on. So each start is a
/// short pulse, told again while the game still wants it.
/// </summary>
/// <remarks>
/// The strengths are rounded to <see cref="Steps"/> levels, so a fading rumble is a handful of calls to Android
/// and not one per frame. No Godot or Java here: this is the part the tests cover, and
/// <see cref="AndroidPadMotors"/> makes the calls.
/// </remarks>
public sealed class AndroidPadPulse
{
    /// <summary>Strengths each motor is rounded to.</summary>
    public const int Steps = 16;

    /// <summary>How long one pulse runs, in milliseconds.</summary>
    public const int PulseMs = 400;

    /// <summary>How long into a pulse it is told again: early enough that a slow frame leaves no gap.</summary>
    public const int RenewMs = 250;

    /// <summary>The shortest time between two pulses: one step of the game, which is as often as it changes its mind.</summary>
    public const int MinGapMs = 33;

    /// <summary>What Android must be told now.</summary>
    public enum Verdict
    {
        /// <summary>Nothing.</summary>
        Unchanged,

        /// <summary>Run the motors at <see cref="Strong"/> and <see cref="Weak"/> for <see cref="PulseMs"/>.</summary>
        Pulse,

        /// <summary>Stop both motors.</summary>
        Stop,
    }

    private int _wantedStrong;
    private int _wantedWeak;
    private ulong _toldAt;

    /// <summary>The low, heavy motor's level as last told, 0..<see cref="Steps"/>.</summary>
    public int Strong { get; private set; }

    /// <summary>The high, light motor's level as last told, 0..<see cref="Steps"/>.</summary>
    public int Weak { get; private set; }

    /// <summary>Whether a pulse was told and not stopped since.</summary>
    public bool Running => Strong != 0 || Weak != 0;

    /// <summary>A strength of 0..1 as a level. Anything above nothing is at least the first, so a faint rumble is still felt.</summary>
    public static int Level(float magnitude) =>
        magnitude > 0f ? Math.Clamp((int)MathF.Round(magnitude * Steps), 1, Steps) : 0;

    /// <summary>A level as the 1..255 Android takes, 0 for none.</summary>
    public static int Amplitude(int level) => level * 255 / Steps;

    /// <summary>States what the motors should do from now on; <see cref="Next"/> says what to tell Android about it.</summary>
    public void Want(float weak, float strong)
    {
        _wantedWeak = Level(weak);
        _wantedStrong = Level(strong);
    }

    /// <summary>
    /// What to tell Android at <paramref name="nowMs"/>: a pulse on a start, a changed level or a renewal, and a
    /// stop, which never waits, once.
    /// </summary>
    public Verdict Next(ulong nowMs)
    {
        if (_wantedStrong == 0 && _wantedWeak == 0)
        {
            bool stop = Running;
            Strong = Weak = 0;
            return stop ? Verdict.Stop : Verdict.Unchanged;
        }

        ulong since = nowMs >= _toldAt ? nowMs - _toldAt : 0;
        bool changed = _wantedStrong != Strong || _wantedWeak != Weak;
        if (Running && since < (ulong)(changed ? MinGapMs : RenewMs))
        {
            return Verdict.Unchanged;
        }

        Strong = _wantedStrong;
        Weak = _wantedWeak;
        _toldAt = nowMs;
        return Verdict.Pulse;
    }
}
