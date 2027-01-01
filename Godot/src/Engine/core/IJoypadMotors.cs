namespace Refii.Core;

/// <summary>
/// Runs a joypad's two motors where Godot itself cannot. Godot takes a vibration on every platform but
/// only carries it out on some, and says nothing when it drops one, so a host that knows better states
/// its own way here (<see cref="Engine_Joypads.Motors"/>).
/// </summary>
public interface IJoypadMotors
{
	/// <summary>Runs <paramref name="joypad"/>'s motors at these strengths (0..1 each) until the next start or stop.</summary>
	void Start(int joypad, float weak, float strong);

	/// <summary>Stops <paramref name="joypad"/>'s motors at once.</summary>
	void Stop(int joypad);
}
