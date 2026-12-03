// Kings of Cricket — procedural placeholder sounds (bat crack, stumps, pad, whoosh, crowd swell).
// No audio files needed for Step 1; replace with recorded clips later through the same methods.
using UnityEngine;

namespace KingsOfCricket.Gameplay
{
    public sealed class SfxPlayer : MonoBehaviour
    {
        AudioSource _src, _crowd;
        AudioClip _bat, _stumps, _pad, _whoosh, _crowdClip;
        const int Rate = 22050;

        void Awake()
        {
            _src = gameObject.AddComponent<AudioSource>(); _src.playOnAwake = false;
            _crowd = gameObject.AddComponent<AudioSource>(); _crowd.playOnAwake = false; _crowd.loop = true; _crowd.volume = 0.12f;
            _bat = Make("bat", 0.12f, (t, i) => Mathf.Exp(-t * 60f) * (Mathf.Sin(t * 2 * Mathf.PI * 1800f) * .6f + Noise(i) * .5f));
            _stumps = Make("stumps", 0.35f, (t, i) => Mathf.Exp(-t * 14f) * (Mathf.Sin(t * 2 * Mathf.PI * 900f) * .5f + Mathf.Sin(t * 2 * Mathf.PI * 1340f) * .3f + Noise(i) * .2f));
            _pad = Make("pad", 0.1f, (t, i) => Mathf.Exp(-t * 50f) * Noise(i) * .7f);
            _whoosh = Make("whoosh", 0.3f, (t, i) => Mathf.Sin(t / .3f * Mathf.PI) * Noise(i) * .25f);
            _crowdClip = Make("crowd", 2f, (t, i) => (Noise(i) * .5f + Noise(i / 7) * .5f) * (.8f + .2f * Mathf.Sin(t * 3f)));
            _crowd.clip = _crowdClip; _crowd.Play();
        }

        static float Noise(int i) { unchecked { uint x = (uint)i * 747796405u + 2891336453u; x = ((x >> (int)((x >> 28) + 4)) ^ x) * 277803737u; return ((x >> 22) ^ x) / (float)uint.MaxValue * 2f - 1f; } }

        static AudioClip Make(string name, float seconds, System.Func<float, int, float> f)
        {
            int n = Mathf.CeilToInt(seconds * Rate);
            var data = new float[n];
            for (int i = 0; i < n; i++) data[i] = Mathf.Clamp(f(i / (float)Rate, i), -1f, 1f);
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        public void Bat(float strength) { _src.pitch = Random.Range(.95f, 1.05f); _src.PlayOneShot(_bat, Mathf.Clamp01(strength)); }
        public void Stumps() { _src.pitch = 1f; _src.PlayOneShot(_stumps, 1f); }
        public void Pad() { _src.pitch = 1f; _src.PlayOneShot(_pad, .8f); }
        public void Whoosh() { _src.pitch = Random.Range(.9f, 1.1f); _src.PlayOneShot(_whoosh, .5f); }
        public void Crowd(float excitement) { StopAllCoroutines(); StartCoroutine(Swell(Mathf.Clamp01(excitement))); }

        System.Collections.IEnumerator Swell(float e)
        {
            float peak = .12f + e * .4f;
            for (float t = 0; t < .3f; t += Time.unscaledDeltaTime) { _crowd.volume = Mathf.Lerp(_crowd.volume, peak, t / .3f); yield return null; }
            for (float t = 0; t < 2f; t += Time.unscaledDeltaTime) { _crowd.volume = Mathf.Lerp(peak, .12f, t / 2f); yield return null; }
        }
    }
}
