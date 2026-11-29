# Local audio (FLOW-10)

Use `OverSmithed.Core.AudioManager.PlaySound(clip)` for an effect,
`AudioManager.PlayMusic(clip)` for a looping track, and
`AudioManager.StopMusic()` to stop the track. Calling `PlayMusic` for
the currently playing clip does not restart it. The two volume settings
are independent, local to each machine, and update playback immediately.

The manager follows the game across scenes and owns the 2D listener.
Do not add another listener to scene cameras while using this setup.
Gameplay and UI call sites, scene-specific track selection, and audio
files are intentionally left to #75 and #76.

## Test

In Unity, open **Window > General > Test Runner > PlayMode**, then run
`AudioManagerTests`. The tests use temporary audio clips.

For an audible check when clips are wired into the game, start a track
and trigger two effects, then change both sliders in Settings. The music
slider should affect only the track, and the effects slider only the
effects. Set each slider to zero to check mute. Change scene, change the
track and stop it; the playback service should stay available throughout.
