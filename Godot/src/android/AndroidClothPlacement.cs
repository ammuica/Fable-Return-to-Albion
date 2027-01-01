using System;
using System.Collections.Generic;

namespace Refii.AndroidRuntime;

/// <summary>
/// <c>android_cloth_big_cores</c>: a large garment's cloth step runs on the phone's faster cores.
/// </summary>
/// <remarks>
/// <para>WHY. The frame waits for the cloth step, but Android sees a pool worker that is busy for a few
/// milliseconds and then idle, and keeps it on a little core to save power. On a Pixel 8 Pro the hero's long
/// coat took 15 ms a frame that way and the game ran at 37 FPS; the same step on the middle cores took 7 ms and
/// it ran at 55. A Galaxy S10e, with faster little cores, took 3 ms.</para>
/// <para>HOW. The worker narrows its own mask for the step and puts it back after, so the pool's other work stays
/// where the scheduler wants it. The fastest core is left to the game thread (<see cref="AndroidGuestPlacement"/>).
/// A phone with fewer than <see cref="AndroidLoadPlacement.MinFasterCpus"/> cores between the two, such as a
/// Snapdragon 8 Elite, has no little cores to avoid and is left alone.</para>
/// </remarks>
internal static class AndroidClothPlacement
{
    /// <summary>The refii.toml key; live, so the two can be compared on a phone in one session.</summary>
    public const string Key = "android_cloth_big_cores";

    private const int MaskBytes = AndroidGuestPlacement.CpuSetWords * sizeof(ulong);

    [ThreadStatic] private static ulong[]? _saved;
    [ThreadStatic] private static ulong[]? _narrowed;

    private static ulong[]? _faster;
    private static volatile bool _enabled;
    private static bool _hooked;

    /// <summary>Whether refii.toml asks for it; on when unset.</summary>
    /// <param name="values">refii.toml.</param>
    public static bool Configured(IReadOnlyDictionary<string, string> values) =>
        Refii.Core.Engine_RefiiConfig.Bool(values, Key, true);

    /// <summary>The cores a cloth step may use: the faster ones without the game thread's, or none when too few remain.</summary>
    /// <param name="maxFrequencies">Each CPU's maximum frequency.</param>
    public static int[] Cpus(IReadOnlyDictionary<int, long> maxFrequencies) =>
        AndroidLoadPlacement.HoldCpus(maxFrequencies, AndroidGuestPlacement.PrimeCpus(maxFrequencies));

    /// <summary>Gives the cloth gate this phone's faster cores. Called once the game starts.</summary>
    /// <param name="values">refii.toml.</param>
    public static void Start(IReadOnlyDictionary<string, string> values)
    {
        if (!Refii.Core.Engine_Platform.IsAndroid)
            return;
        int[] cpus = Cpus(AndroidGuestPlacement.ReadMaxFrequencies());
        if (cpus.Length == 0)
            return;

        _faster = AndroidGuestPlacement.MaskOf(cpus);
        _enabled = Configured(values);
        Refii.Physics.ClothSolveGate.EnterFastCores = Enter;
        Refii.Physics.ClothSolveGate.LeaveFastCores = Leave;
        Godot.GD.Print($"[android] large cloth steps {(_enabled ? "on " + AndroidGuestPlacement.Describe(cpus) : "where the scheduler puts them")} ({Key})");
        if (_hooked)
            return;
        _hooked = true;
        Refii.Core.Engine_RefiiConfig.OnConfigChanged += (name, _) =>
        {
            if (name.Equals(Key, StringComparison.OrdinalIgnoreCase))
                _enabled = Configured(Refii.Core.Engine_RefiiConfig.Read(out _));
        };
    }

    /// <summary>The part of a thread's mask on the faster cores. False when that is nothing, or all of it already.</summary>
    /// <param name="mask">The thread's own mask.</param>
    /// <param name="faster">The faster cores.</param>
    /// <param name="result">The mask to give it.</param>
    public static bool Narrow(ReadOnlySpan<ulong> mask, ReadOnlySpan<ulong> faster, Span<ulong> result)
    {
        bool any = false, changed = false;
        for (int word = 0; word < result.Length; word++)
        {
            result[word] = mask[word] & faster[word];
            any |= result[word] != 0UL;
            changed |= result[word] != mask[word];
        }

        return any && changed;
    }

    /// <summary>Moves the calling worker onto the faster cores; true when <see cref="Leave"/> has to put it back.</summary>
    private static bool Enter()
    {
        if (!_enabled || _faster is not { } faster)
            return false;
        ulong[] saved = _saved ??= new ulong[AndroidGuestPlacement.CpuSetWords];
        ulong[] narrowed = _narrowed ??= new ulong[AndroidGuestPlacement.CpuSetWords];
        return AndroidGuestPlacement.SchedGetAffinity(0, MaskBytes, saved) == 0 &&
            Narrow(saved, faster, narrowed) &&
            AndroidGuestPlacement.SchedSetAffinity(0, MaskBytes, narrowed) == 0;
    }

    /// <summary>Gives the calling worker the mask it had, so its next work item goes where the scheduler wants it.</summary>
    private static void Leave()
    {
        if (_saved is { } saved)
            AndroidGuestPlacement.SchedSetAffinity(0, MaskBytes, saved);
    }
}
