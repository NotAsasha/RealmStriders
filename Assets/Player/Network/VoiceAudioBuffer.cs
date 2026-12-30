using System;
using UnityEngine;

namespace Player.Network
{
    public class VoiceAudioBuffer
    {
        private readonly float[] buffer;
        private readonly int bufferSize;
        private readonly int prebufferThreshold;
        private readonly int maxLatencySamples;
        private readonly int catchupTargetSamples;
        private readonly int fadeSamples;
        private readonly float hpfCoeff;

        private int writePosition;
        private int readPosition;
        private int bufferedSamples;
        private bool isBuffering = true;

        private float hpfPrevIn;
        private float hpfPrevOut;
        private float lastOutputSample;
        private int fadeInRemaining;

        // Base boost for raw Steam voice PCM before smooth soft-limiting.
        private const float BaseVoiceGain = 3.6f;
        private const float HighPassCutoffHz = 80f;

        private readonly object lockObj = new();

        public bool HasBufferedAudio
        {
            get
            {
                lock (lockObj)
                {
                    return (!isBuffering && bufferedSamples > 0) || Math.Abs(lastOutputSample) > 0.0001f;
                }
            }
        }

        public VoiceAudioBuffer(
            int sampleRate,
            float bufferSeconds = 1.0f,
            float prebufferSeconds = 0.06f,
            float maxLatencySeconds = 0.35f)
        {
            int safeRate = Math.Max(sampleRate, 8000);
            bufferSize = Math.Max(1024, (int)(safeRate * Math.Max(bufferSeconds, 0.25f)));
            buffer = new float[bufferSize];
            prebufferThreshold = Math.Clamp((int)(safeRate * Math.Max(prebufferSeconds, 0.02f)), 128, bufferSize / 4);
            maxLatencySamples = Math.Clamp((int)(safeRate * Math.Max(maxLatencySeconds, prebufferSeconds * 2f)), prebufferThreshold * 2, bufferSize - 256);
            catchupTargetSamples = Math.Min(maxLatencySamples / 2, prebufferThreshold * 2);
            fadeSamples = Math.Clamp(safeRate / 400, 16, 128); // ~2.5 ms smooth anti-click ramp
            hpfCoeff = Mathf.Exp(-2f * Mathf.PI * HighPassCutoffHz / safeRate);
        }

        /// <summary>
        /// Writes 16-bit mono PCM audio with normalized per-player volume (1.0 = 100%, 2.0 = 200%).
        /// </summary>
        public void WriteData(byte[] uncompressedData, int size, float normalizedVolume = 1.0f)
        {
            if (uncompressedData == null || normalizedVolume <= 0.001f) return;

            int validBytes = Math.Min(size, uncompressedData.Length) & ~1;
            int sampleCount = validBytes / 2;
            if (sampleCount <= 0) return;

            float userGain = Mathf.Clamp(normalizedVolume, 0f, 3f);

            lock (lockObj)
            {
                for (int i = 0; i < validBytes; i += 2)
                {
                    short pcm = (short)(uncompressedData[i] | (uncompressedData[i + 1] << 8));
                    float raw = pcm * (1f / 32768f);

                    // 1-pole high-pass removes DC offset and sub-audible mic rumble/thumps.
                    float filtered = hpfCoeff * (hpfPrevOut + raw - hpfPrevIn);
                    hpfPrevIn = raw;
                    hpfPrevOut = filtered;

                    // Level voice cleanly first, then scale by the user's volume slider so lowering
                    // a loud player truly reduces loudness instead of staying pinned to clip ceiling.
                    float leveled = SoftLimit(filtered * BaseVoiceGain, 0.60f, 0.95f);
                    float finalSample = SoftLimit(leveled * userGain, 0.85f, 0.98f);

                    buffer[writePosition] = finalSample;
                    writePosition++;
                    if (writePosition >= bufferSize) writePosition = 0;
                }

                bufferedSamples += sampleCount;

                // Cap latency buildup after lag spikes or clock drift instead of lagging seconds behind.
                if (bufferedSamples > maxLatencySamples)
                {
                    int target = Math.Min(catchupTargetSamples, bufferSize / 2);
                    readPosition = (writePosition - target + bufferSize) % bufferSize;
                    bufferedSamples = target;
                    fadeInRemaining = fadeSamples;
                }

                if (isBuffering && bufferedSamples >= prebufferThreshold)
                {
                    isBuffering = false;
                    fadeInRemaining = fadeSamples;
                }
            }
        }

        public void ReadData(float[] output)
        {
            if (output == null || output.Length == 0) return;

            lock (lockObj)
            {
                if (isBuffering || bufferedSamples <= 0)
                {
                    WriteUnderrunDecay(output, 0);
                    isBuffering = true;
                    return;
                }

                int i = 0;
                for (; i < output.Length && bufferedSamples > 0; i++)
                {
                    float s = buffer[readPosition];
                    readPosition++;
                    if (readPosition >= bufferSize) readPosition = 0;
                    bufferedSamples--;

                    if (fadeInRemaining > 0)
                    {
                        float t = 1f - (fadeInRemaining / (float)fadeSamples);
                        s = lastOutputSample + (s - lastOutputSample) * t;
                        fadeInRemaining--;
                    }

                    output[i] = s;
                    lastOutputSample = s;
                }

                if (i < output.Length)
                {
                    isBuffering = true;
                    WriteUnderrunDecay(output, i);
                }
            }
        }

        /// <summary>
        /// Additively mixes this stream into <paramref name="output"/> with zero allocations.
        /// Returns true if any non-silent audio was written.
        /// </summary>
        public bool MixInto(float[] output)
        {
            if (output == null || output.Length == 0) return false;

            lock (lockObj)
            {
                if (isBuffering || bufferedSamples <= 0)
                {
                    if (Math.Abs(lastOutputSample) <= 0.0001f)
                    {
                        lastOutputSample = 0f;
                        isBuffering = true;
                        return false;
                    }

                    MixUnderrunDecay(output, 0);
                    isBuffering = true;
                    return true;
                }

                int i = 0;
                for (; i < output.Length && bufferedSamples > 0; i++)
                {
                    float s = buffer[readPosition];
                    readPosition++;
                    if (readPosition >= bufferSize) readPosition = 0;
                    bufferedSamples--;

                    if (fadeInRemaining > 0)
                    {
                        float t = 1f - (fadeInRemaining / (float)fadeSamples);
                        s = lastOutputSample + (s - lastOutputSample) * t;
                        fadeInRemaining--;
                    }

                    output[i] += s;
                    lastOutputSample = s;
                }

                if (i < output.Length)
                {
                    isBuffering = true;
                    MixUnderrunDecay(output, i);
                }

                return true;
            }
        }

        public void Clear()
        {
            lock (lockObj)
            {
                writePosition = 0;
                readPosition = 0;
                bufferedSamples = 0;
                isBuffering = true;
                hpfPrevIn = 0f;
                hpfPrevOut = 0f;
                lastOutputSample = 0f;
                fadeInRemaining = 0;
            }
        }

        public static float SoftLimit(float x, float knee = 0.70f, float ceiling = 0.98f)
        {
            float absX = x >= 0f ? x : -x;
            if (absX <= knee) return x;

            float headroom = ceiling - knee;
            float excess = (absX - knee) / headroom;
            float limited = knee + headroom * (excess / (1f + excess));
            return x >= 0f ? limited : -limited;
        }

        private void WriteUnderrunDecay(float[] output, int startIndex)
        {
            float s = lastOutputSample;
            if (Math.Abs(s) <= 0.0001f)
            {
                Array.Clear(output, startIndex, output.Length - startIndex);
                lastOutputSample = 0f;
                return;
            }

            float decayStep = s / fadeSamples;
            int i = startIndex;
            for (; i < output.Length && Math.Abs(s) > 0.0001f; i++)
            {
                s -= decayStep;
                if ((decayStep > 0f && s < 0f) || (decayStep < 0f && s > 0f)) s = 0f;
                output[i] = s;
            }

            if (i < output.Length)
            {
                Array.Clear(output, i, output.Length - i);
            }

            lastOutputSample = s;
        }

        private void MixUnderrunDecay(float[] output, int startIndex)
        {
            float s = lastOutputSample;
            float decayStep = s / fadeSamples;
            int i = startIndex;
            for (; i < output.Length && Math.Abs(s) > 0.0001f; i++)
            {
                s -= decayStep;
                if ((decayStep > 0f && s < 0f) || (decayStep < 0f && s > 0f)) s = 0f;
                output[i] += s;
            }

            lastOutputSample = s;
        }
    }
}
