using GdUnit4;
using Refii.AndroidRuntime;
using Refii.Launcher.Core;
using Refii.Physics;
using System.Collections.Generic;
using System.Linq;
using static GdUnit4.Assertions;

namespace Refii.Tests;

/// <summary>`android_cloth_big_cores`: the setting, the cores it picks, and the move around a cloth step.</summary>
[TestSuite]
public sealed class AndroidClothPlacementTests
{
    private static Dictionary<int, long> Phone(params long[] frequencies) =>
        frequencies.Select((frequency, cpu) => (frequency, cpu)).ToDictionary(c => c.cpu, c => c.frequency);

    /// <summary>On unless refii.toml says false, and the same in every preset.</summary>
    [TestCase]
    public void OnUnlessConfiguredOff()
    {
        AssertThat(AndroidClothPlacement.Configured(new Dictionary<string, string>())).IsTrue();
        AssertThat(AndroidClothPlacement.Configured(new Dictionary<string, string> { [AndroidClothPlacement.Key] = "false" })).IsFalse();
        AssertThat(RuntimeCVarSet.All.First(d => d.Name == AndroidClothPlacement.Key).DefaultValue).IsEqual("true");
        foreach (string preset in GraphicsPresets.Order)
            AssertThat(GraphicsPresets.Values(preset, SettingMetadata.MobilePhone)!.ContainsKey(AndroidClothPlacement.Key)).IsFalse();
    }

    /// <summary>The middle cores of a Tensor G3 and a Snapdragon 855; nothing on an 8 Elite, which has no little cores.</summary>
    [TestCase]
    public void PicksTheCoresBetweenTheLittleOnesAndTheGameThreads()
    {
        AssertThat(AndroidClothPlacement.Cpus(Phone(1704000, 1704000, 1704000, 1704000, 2367000, 2367000, 2367000, 2367000, 2914000)))
            .IsEqual(new[] { 4, 5, 6, 7 });
        AssertThat(AndroidClothPlacement.Cpus(Phone(1785600, 1785600, 1785600, 1785600, 2419200, 2419200, 2419200, 2841600)))
            .IsEqual(new[] { 4, 5, 6 });
        AssertThat(AndroidClothPlacement.Cpus(Phone(4320000, 4320000, 3532800, 3532800, 3532800, 3532800, 3532800, 3532800))).IsEmpty();
        AssertThat(AndroidClothPlacement.Cpus(new Dictionary<int, long>())).IsEmpty();
    }

    /// <summary>A worker keeps only the faster cores it was allowed, and is not moved when none are or all already are.</summary>
    [TestCase]
    public void NarrowsToTheFasterCoresOfTheThreadsOwnMask()
    {
        ulong[] faster = { 0xF0 }, result = new ulong[1];
        AssertThat(AndroidClothPlacement.Narrow(new ulong[] { 0xFF }, faster, result)).IsTrue();
        AssertThat(result[0]).IsEqual(0xF0UL);
        AssertThat(AndroidClothPlacement.Narrow(new ulong[] { 0x3F }, faster, result)).IsTrue();
        AssertThat(result[0]).IsEqual(0x30UL);
        AssertThat(AndroidClothPlacement.Narrow(new ulong[] { 0x0F }, faster, result)).IsFalse();
        AssertThat(AndroidClothPlacement.Narrow(new ulong[] { 0xF0 }, faster, result)).IsFalse();
    }

    /// <summary>The coat counts as heavy; banners and cobwebs do not.</summary>
    [TestCase]
    public void OnlyLargeClothIsHeavy()
    {
        AssertThat(Engine_ClothBody.IsHeavy(1519)).IsTrue();
        AssertThat(Engine_ClothBody.IsHeavy(260)).IsFalse();
    }

    /// <summary>
    /// A whole step: a heavy one is moved before the solve and put back after, even when the solve fails; a light
    /// one, a refused move and a step the main thread takes over are not touched.
    /// </summary>
    [TestCase]
    public void AHeavyStepIsMovedAroundTheSolveAndPutBack()
    {
        System.Func<bool>? enter = ClothSolveGate.EnterFastCores;
        System.Action? leave = ClothSolveGate.LeaveFastCores;
        var log = new List<string>();
        bool taken = true;
        try
        {
            ClothSolveGate.EnterFastCores = () => { log.Add("enter"); return taken; };
            ClothSolveGate.LeaveFastCores = () => log.Add("leave");

            var heavy = new ClothSolveGate(() => log.Add("solve")) { Heavy = true };
            heavy.IssueWithoutQueueing();
            heavy.TryExecuteWorkerStep();
            AssertThat(string.Join(" ", log)).IsEqual("enter solve leave");

            log.Clear();
            taken = false;
            heavy.IssueWithoutQueueing();
            heavy.TryExecuteWorkerStep();
            AssertThat(string.Join(" ", log)).IsEqual("enter solve");

            log.Clear();
            taken = true;
            heavy.IssueWithoutQueueing();
            AssertThat(heavy.CompleteOrSteal()).IsTrue();
            AssertThat(string.Join(" ", log)).IsEqual("solve");

            log.Clear();
            var light = new ClothSolveGate(() => log.Add("solve"));
            light.IssueWithoutQueueing();
            light.TryExecuteWorkerStep();
            AssertThat(string.Join(" ", log)).IsEqual("solve");

            log.Clear();
            var failing = new ClothSolveGate(() => throw new System.InvalidOperationException()) { Heavy = true };
            failing.IssueWithoutQueueing();
            failing.TryExecuteWorkerStep();
            AssertThat(string.Join(" ", log)).IsEqual("enter leave");
        }
        finally
        {
            ClothSolveGate.EnterFastCores = enter;
            ClothSolveGate.LeaveFastCores = leave;
        }
    }
}
