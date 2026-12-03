// Kings of Cricket — random sources. Mulberry32 is bit-identical to the JS/TS version,
// so a seeded ball resolves the same on the Unity client, the Node.js server and in tests.
namespace KingsOfCricket.Rules
{
    public interface IRng
    {
        /// <summary>Uniform double in [0,1).</summary>
        double Next();
    }

    public sealed class Mulberry32 : IRng
    {
        uint _state;
        public Mulberry32(uint seed) { _state = seed; }

        public double Next()
        {
            unchecked
            {
                _state += 0x6D2B79F5u;
                uint t = _state;
                t = (t ^ (t >> 15)) * (1u | t);
                t ^= t + (t ^ (t >> 7)) * (61u | t);
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        }
    }

    /// <summary>Non-deterministic source for offline play (seeded from the clock).</summary>
    public sealed class SystemRng : IRng
    {
        readonly System.Random _r;
        public SystemRng(int? seed = null) { _r = seed.HasValue ? new System.Random(seed.Value) : new System.Random(); }
        public double Next() => _r.NextDouble();
    }

    public static class RngExt
    {
        public static bool Chance(this IRng r, double p) => r.Next() < p;
        public static T Pick<T>(this IRng r, T[] a) => a[(int)System.Math.Floor(r.Next() * a.Length)];

        /// <summary>Phase 1 wpick(): weighted pick, same iteration and subtraction order as JS.</summary>
        public static T WPick<T>(this IRng r, params (T item, double w)[] items)
        {
            double t = 0;
            for (int i = 0; i < items.Length; i++) t += items[i].w;
            double x = r.Next() * t;
            for (int i = 0; i < items.Length; i++)
            {
                x -= items[i].w;
                if (x <= 0) return items[i].item;
            }
            return items[items.Length - 1].item;
        }
    }
}
