namespace Refii.Tests;

using System;
using System.Collections.Generic;
using GdUnit4;
using static GdUnit4.Assertions;
using Refii.AndroidRuntime;
using Refii.Core;
using Refii.Game;

/// <summary>
/// A controller on Android: it counts as a controller whatever it is called, its hits reach its own motors, and
/// those never buzz on when nobody says stop.
/// </summary>
[TestSuite]
public class AndroidPadRumbleTests
{
	/// <summary>Stands in for the phone: each joypad's pulses, and what Android's device of it was last told.</summary>
	private sealed class Phone : IJoypadMotors
	{
		public readonly AndroidPadDevices Devices = new();
		public readonly Dictionary<int, AndroidPadPulse> Pulses = new();
		public readonly Dictionary<int, (int Strong, int Weak)> Felt = new();
		public ulong Now;

		public void Start(int joypad, float weak, float strong)
		{
			if (!Pulses.TryGetValue(joypad, out AndroidPadPulse? pulse)) Pulses[joypad] = pulse = new AndroidPadPulse();
			pulse.Want(weak, strong);
			if (pulse.Next(Now) != AndroidPadPulse.Verdict.Unchanged && Devices.DeviceOf(joypad) is { } device)
			{
				Felt[device] = (pulse.Strong, pulse.Weak);
			}
		}

		public void Stop(int joypad) => Start(joypad, 0f, 0f);
	}

	[AfterTest]
	public void GiveTheMotorsBack() => Engine_Joypads.Motors = null;

	[TestCase]
	public void EveryControllerCountsOnAPhone()
	{
		// Issue 218: the list has no "8BitDo SN30 Pro", and the phone rumbled in its place.
		AssertThat(Engine_Joypads.IsMapped(listed: false, mobileOs: true)).IsTrue();
		AssertThat(Engine_Joypads.IsMapped(listed: true, mobileOs: true)).IsTrue();
		// A desktop's unlisted joypad may be a keyboard's or mouse's spare interface, as before.
		AssertThat(Engine_Joypads.IsMapped(listed: false, mobileOs: false)).IsFalse();
		AssertThat(Engine_Joypads.IsMapped(listed: true, mobileOs: false)).IsTrue();
	}

	[TestCase]
	public void TheDeviceLastUsedGetsTheRumble()
	{
		AssertThat(GameInput.HandheldTakesRumble(mobileOs: true, touch: true)).IsTrue();
		AssertThat(GameInput.HandheldTakesRumble(mobileOs: true, touch: false)).IsFalse();
		AssertThat(GameInput.HandheldTakesRumble(mobileOs: false, touch: true)).IsFalse();
	}

	[TestCase]
	public void AFaintRumbleIsStillFeltAndFullIsFull()
	{
		AssertThat(AndroidPadPulse.Level(0f)).IsEqual(0);
		AssertThat(AndroidPadPulse.Level(0.001f)).IsEqual(1);
		AssertThat(AndroidPadPulse.Level(1f)).IsEqual(AndroidPadPulse.Steps);
		AssertThat(AndroidPadPulse.Level(2f)).IsEqual(AndroidPadPulse.Steps);
		// Android takes 1..255 and refuses the rest.
		AssertThat(AndroidPadPulse.Amplitude(1) >= 1).IsTrue();
		AssertThat(AndroidPadPulse.Amplitude(AndroidPadPulse.Steps)).IsEqual(255);
	}

	[TestCase]
	public void ASteadyRumbleIsRenewedBeforeItEndsAndStopsAtOnce()
	{
		var pulse = new AndroidPadPulse();
		pulse.Want(0.25f, 0.5f);
		AssertThat(pulse.Next(0)).IsEqual(AndroidPadPulse.Verdict.Pulse);
		AssertThat(pulse.Strong).IsEqual(8);
		AssertThat(pulse.Weak).IsEqual(4);

		ulong last = 0;
		for (ulong now = 33; now <= 2000; now += 33)
		{
			if (pulse.Next(now) != AndroidPadPulse.Verdict.Pulse) continue;
			AssertThat(now - last < AndroidPadPulse.PulseMs).IsTrue();
			AssertThat(now - last >= AndroidPadPulse.RenewMs).IsTrue();
			last = now;
		}

		AssertThat(last > 0).IsTrue();
		pulse.Want(0f, 0f);
		AssertThat(pulse.Next(last + 1)).IsEqual(AndroidPadPulse.Verdict.Stop);
		AssertThat(pulse.Running).IsFalse();
		AssertThat(pulse.Next(last + 2)).IsEqual(AndroidPadPulse.Verdict.Unchanged);
	}

	[TestCase]
	public void AFadingRumbleIsAHandfulOfCalls()
	{
		var pulse = new AndroidPadPulse();
		int calls = 0;
		for (ulong frame = 0; frame <= 120; ++frame)
		{
			pulse.Want(0f, 1f - frame / 120f);
			if (pulse.Next(frame * 1000 / 120) != AndroidPadPulse.Verdict.Unchanged) ++calls;
		}

		AssertThat(calls <= AndroidPadPulse.Steps + 2).IsTrue();
		AssertThat(pulse.Running).IsFalse();

		// A change inside the gap waits for it, then is told.
		pulse.Want(0f, 1f);
		AssertThat(pulse.Next(5000)).IsEqual(AndroidPadPulse.Verdict.Pulse);
		pulse.Want(0f, 0.5f);
		AssertThat(pulse.Next(5010)).IsEqual(AndroidPadPulse.Verdict.Unchanged);
		AssertThat(pulse.Next(5000 + AndroidPadPulse.MinGapMs)).IsEqual(AndroidPadPulse.Verdict.Pulse);
		AssertThat(pulse.Strong).IsEqual(8);
	}

	[TestCase]
	public void AControllerIsFoundByTheNameGodotKeeps()
	{
		// As read from Godot on a phone: the first 16 letters.
		AssertThat(AndroidPadDevices.GuidOf("Xbox Wireless Controller")).IsEqual("58626f7820576972656c65737320436f");
		AssertThat(AndroidPadDevices.GuidOf("8BitDo SN30 Pro")).IsEqual("38426974446f20534e33302050726f");
		AssertThat(AndroidPadDevices.GuidOf(string.Empty)).IsEqual(string.Empty);

		var devices = new AndroidPadDevices();
		string pad = AndroidPadDevices.GuidOf("8BitDo SN30 Pro");
		AssertThat(devices.Pair(new[] { (0, pad) }, new[] { (4, "Headset"), (9, "8BitDo SN30 Pro") }).Count).IsEqual(1);
		AssertThat(devices.DeviceOf(0)).IsEqual(9);
		AssertThat(devices.DeviceOf(1)).IsNull();
		// Nothing of that name: no device rather than somebody else's.
		AssertThat(devices.Pair(new[] { (0, pad), (1, AndroidPadDevices.GuidOf("Other")) }, new[] { (9, "8BitDo SN30 Pro") }).Count).IsEqual(0);
		AssertThat(devices.DeviceOf(1)).IsNull();
	}

	[TestCase]
	public void TwinControllersKeepTheirOwnMotorsAfterOneReconnects()
	{
		const string Name = "Xbox Wireless Controller";
		string guid = AndroidPadDevices.GuidOf(Name);
		var devices = new AndroidPadDevices();
		devices.Pair(new[] { (1, guid), (0, guid) }, new[] { (8, Name), (7, Name) });
		AssertThat(devices.DeviceOf(0)).IsEqual(7);
		AssertThat(devices.DeviceOf(1)).IsEqual(8);

		// The first one drops out and comes back: Android gives it a new device, Godot its old number.
		devices.Release(0);
		AssertThat(devices.DeviceOf(0)).IsNull();
		devices.Pair(new[] { (0, guid), (1, guid) }, new[] { (8, Name), (11, Name) });
		AssertThat(devices.DeviceOf(0)).IsEqual(11);
		AssertThat(devices.DeviceOf(1)).IsEqual(8);
	}

	/// <summary>The whole way: two players, the same controller twice, and a hit on player two.</summary>
	[TestCase]
	public void AHitOnPlayerTwoIsFeltInPlayerTwosController()
	{
		const string Name = "8BitDo SN30 Pro";
		string guid = AndroidPadDevices.GuidOf(Name);
		var phone = new Phone();
		phone.Devices.Pair(new[] { (0, guid), (1, guid) }, new[] { (7, Name), (8, Name) });
		Engine_Joypads.Motors = phone;

		// What the game says for each player's pad, told only when it changes, then the joypad holding the pad.
		var players = new[] { new Engine_Rumble(), new Engine_Rumble() };
		void Frame(ulong now, params (uint Left, uint Right)[] stated)
		{
			phone.Now = now;
			for (int pad = 0; pad < players.Length; ++pad)
			{
				switch (players[pad].Observe(stated[pad].Left, stated[pad].Right))
				{
					case Engine_Rumble.Verdict.Start: Engine_Joypads.StartVibration(pad, players[pad].Weak, players[pad].Strong); break;
					case Engine_Rumble.Verdict.Stop: Engine_Joypads.StopVibration(pad); break;
				}
			}
		}

		Frame(0, (0, 0), (0, 0));
		AssertThat(phone.Felt.Count).IsEqual(0);
		Frame(33, (0, 0), (0xFFFF, 0x4000));
		AssertThat(phone.Felt.ContainsKey(7)).IsFalse();
		AssertThat(phone.Felt[8]).IsEqual((AndroidPadPulse.Steps, 4));
		Frame(66, (0, 0), (0, 0));
		AssertThat(phone.Felt[8]).IsEqual((0, 0));
	}
}
