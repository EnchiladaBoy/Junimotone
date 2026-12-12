namespace Simulator;

/// <summary>Stable seeds (HashCode.Combine is randomised per process, so runs wouldn't repeat).</summary>
public static class Seeds
{
    public static int For(string a, int b)
    {
        unchecked
        {
            uint h = 2166136261;
            foreach (char c in a) h = (h ^ c) * 16777619;
            h = (h ^ (uint)b) * 16777619;
            return (int)(h & 0x7fffffff);
        }
    }
}
