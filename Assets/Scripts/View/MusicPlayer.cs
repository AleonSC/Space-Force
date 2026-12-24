using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Background music. The playlist is whatever audio files are in <c>Assets/Resources/Orbital/Music</c>, in order
    /// of file name: to change the music, change the files. The volume is set in the pause menu and remembered;
    /// [V] mutes it together with the other sounds (<see cref="GameAudio.Muted"/>).
    /// </summary>
    public sealed class MusicPlayer : MonoBehaviour
    {
        /// <summary>The playlist's folder, inside any Resources folder.</summary>
        public const string Folder = "Orbital/Music";

        private const string VolumePref = "Orbital.MusicVolume";
        private const float DefaultVolume = 0.6f;
        /// <summary>Silence between two tracks, in seconds.</summary>
        private const float Gap = 2f;

        private static MusicPlayer _instance;

        private AudioSource _source;
        private AudioClip[] _tracks;
        private int _next;
        private float _wait;

        /// <summary>0..1, as shown on the slider.</summary>
        public static float Volume
        {
            get => Mathf.Clamp01(PlayerPrefs.GetFloat(VolumePref, DefaultVolume));
            set
            {
                PlayerPrefs.SetFloat(VolumePref, Mathf.Clamp01(value));
                if (_instance != null) _instance.ApplyVolume();
            }
        }

        /// <summary>Starts the music. It stands apart from the game's objects, so a new game does not interrupt it.</summary>
        public static void Create()
        {
            if (_instance != null) return;
            var tracks = Resources.LoadAll<AudioClip>(Folder);
            if (tracks.Length == 0) return;
            System.Array.Sort(tracks, (a, b) => string.CompareOrdinal(a.name, b.name));

            _instance = new GameObject("Music").AddComponent<MusicPlayer>();
            _instance._tracks = tracks;
            var src = _instance._source = _instance.gameObject.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.priority = 0; // never dropped to make room for a sound effect
            src.loop = tracks.Length == 1;
            _instance.ApplyVolume();
        }

        /// <summary>Squared, because loudness is heard that way: half the slider sounds about half as loud.</summary>
        private void ApplyVolume() => _source.volume = Volume * Volume;

        private void Update()
        {
            if (_source.isPlaying) { _wait = Gap; return; }
            _wait -= Time.unscaledDeltaTime;
            if (_wait > 0f) return;
            _wait = Gap; // also after a track that cannot be played, so a broken file is passed over
            _source.clip = _tracks[_next];
            _source.Play();
            _next = (_next + 1) % _tracks.Length;
        }
    }
}
