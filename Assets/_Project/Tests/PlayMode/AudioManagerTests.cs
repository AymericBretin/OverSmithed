using System.Collections;
using System.Linq;
using NUnit.Framework;
using OverSmithed.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace OverSmithed.Tests
{
    public class AudioManagerTests
    {
        [Test]
        public void UsesSavedVolumesAndAppliesChangesIndependently()
        {
            var manager = Object.FindFirstObjectByType<AudioManager>();
            Assert.That(manager, Is.Not.Null);
            var sources = manager.GetComponents<AudioSource>();
            Assert.That(sources.Length, Is.EqualTo(2));
            var music = sources.Single(source => source.loop);
            var effects = sources.Single(source => !source.loop);
            float originalMusic = GameSettings.MusicVolume;
            float originalEffects = GameSettings.EffectsVolume;

            try
            {
                Assert.That(music.volume, Is.EqualTo(originalMusic).Within(0.001f));
                Assert.That(effects.volume, Is.EqualTo(originalEffects).Within(0.001f));
                GameSettings.MusicVolume = 0.25f;
                GameSettings.EffectsVolume = 0.65f;
                Assert.That(music.volume, Is.EqualTo(0.25f).Within(0.001f));
                Assert.That(effects.volume, Is.EqualTo(0.65f).Within(0.001f));
                GameSettings.MusicVolume = 0f;
                Assert.That(music.volume, Is.Zero);
                Assert.That(effects.volume, Is.EqualTo(0.65f).Within(0.001f));
                GameSettings.EffectsVolume = 0f;
                Assert.That(effects.volume, Is.Zero);
            }
            finally
            {
                GameSettings.MusicVolume = originalMusic;
                GameSettings.EffectsVolume = originalEffects;
            }
        }

        [UnityTest]
        public IEnumerator MusicCanBeReplacedAndStoppedAndSurvivesSceneUnload()
        {
            var manager = Object.FindFirstObjectByType<AudioManager>();
            Assert.That(manager, Is.Not.Null);
            var music = manager.GetComponents<AudioSource>().Single(source => source.loop);
            var firstTrack = AudioClip.Create("First test track", 44100, 1, 44100, false);
            var secondTrack = AudioClip.Create("Second test track", 44100, 1, 44100, false);
            var scene = SceneManager.CreateScene("Audio Manager Test Scene");

            try
            {
                AudioManager.PlayMusic(firstTrack);
                Assert.That(music.clip, Is.SameAs(firstTrack));
                AudioManager.PlaySound(secondTrack);
                Assert.That(music.clip, Is.SameAs(firstTrack));
                AudioManager.PlayMusic(secondTrack);
                Assert.That(music.clip, Is.SameAs(secondTrack));

                yield return SceneManager.UnloadSceneAsync(scene);

                Assert.That(Object.FindObjectsByType<AudioManager>(FindObjectsSortMode.None),
                    Is.EqualTo(new[] { manager }));
                Assert.That(manager.GetComponents<AudioListener>().Length, Is.EqualTo(1));
                Assert.That(music.clip, Is.SameAs(secondTrack));

                AudioManager.StopMusic();
                Assert.That(music.clip, Is.Null);
                Assert.That(music.isPlaying, Is.False);
            }
            finally
            {
                AudioManager.StopMusic();
                if (scene.isLoaded)
                {
                    SceneManager.UnloadSceneAsync(scene);
                }
                Object.Destroy(firstTrack);
                Object.Destroy(secondTrack);
            }
        }
    }
}
