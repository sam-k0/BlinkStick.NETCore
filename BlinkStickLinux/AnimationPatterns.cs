namespace BlinkStickLinux;

public enum AnimMode
{
    Off,
    Sinewave,
    Droplet,
    Wave,
}

public static class AnimationPatterns
{
    // Wave mode: every LED sits on this floor and the wave interpolates up to 1.0
    private const double WaveFloor = 0.30;

    // Droplet mode: per-tick release factor
    private const double DropletDecay = 0.50;

    // Droplet mode: per-tick chance that a random LED drops to full intensity
    private const double DropletSpawnChance = 0.35;

    // Reads the previous intensities, mutates them in place, returns RGB = color * intensity
    public static byte[] Pattern(AnimMode mode, double time, int leds, (byte r, byte g, byte b) color, double[] intensity)
    {
        int n = leds;
        double t = Math.Max(time, 0.0);

        switch (mode)
        {
            case AnimMode.Off:
                // No animation: every LED at full brightness.
                for (int i = 0; i < n; i++)
                {
                    intensity[i] = 1.0;
                }
                break;

            case AnimMode.Sinewave:
                // A traveling sine across the whole strip.
                for (int i = 0; i < n; i++)
                {
                    double phase = 2.0 * Math.PI * (i / (double)n - t);
                    intensity[i] = 0.5 + 0.5 * Math.Sin(phase);
                }
                break;

            case AnimMode.Wave:
                double speed = n / 4.0; // LEDs per second, one lap ~4 s
                double center = (t * speed) % n;
                double width = 3.0;
                for (int i = 0; i < n; i++)
                {
                    double dist = Math.Abs(i - center);
                    dist = Math.Min(dist, n - dist); // wrap around the ends
                    double hump = Math.Exp(-(dist * dist) / (2.0 * width * width));
                    intensity[i] = WaveFloor + (1.0 - WaveFloor) * hump;
                }
                break;

            case AnimMode.Droplet:
                // Raindrops: decay everything, then drop a random LED to 100%.
                for (int i = 0; i < n; i++)
                {
                    intensity[i] *= DropletDecay;
                }
                if (PseudoRandom01(t) < DropletSpawnChance)
                {
                    int led = (int)(PseudoRandom01(t + 100.0) * n);
                    intensity[led] = 1.0;
                }
                break;
        }

        var result = new byte[n * 3];
        for (int i = 0; i < n; i++)
        {
            double v = Math.Clamp(intensity[i], 0.0, 1.0);
            int idx = i * 3;
            result[idx] = (byte)(color.r * v);
            result[idx + 1] = (byte)(color.g * v);
            result[idx + 2] = (byte)(color.b * v);
        }

        return result;
    }

    // Cheap deterministic hash of seed into [0, 1).
    private static double PseudoRandom01(double seed)
    {
        double x = Math.Sin(seed * 12.9898) * 43758.5453;
        return x - Math.Floor(x);
    }
}
