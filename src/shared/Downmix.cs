using System;

namespace BgmSplit;

public static unsafe class Downmix
{
    private const float Half = 0.70710678f;

    public static void Add(float* source, int channels, int frames, float gain, Span<float> stereo)
    {
        for (var i = 0; i < frames; i++, source += channels)
        {
            float left, right;
            if (channels == 8)
            {
                var center = source[2] * Half;
                left = source[0] + center + ((source[4] + source[6]) * Half);
                right = source[1] + center + ((source[5] + source[7]) * Half);
            }
            else if (channels == 16)
            {
                left = (source[0] + source[1]) * Half;
                right = (source[0] - source[1]) * Half;
            }
            else
            {
                left = source[0];
                right = source[channels > 1 ? 1 : 0];
            }

            stereo[i * 2] += left * gain;
            stereo[(i * 2) + 1] += right * gain;
        }
    }
}
