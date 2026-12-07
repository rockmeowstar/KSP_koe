using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using UnityEngine;

public sealed class DragPowCache
{
    [StructLayout(LayoutKind.Explicit)]
    struct FloatWord
    {
        [FieldOffset(0)] internal uint Word;
        [FieldOffset(0)] internal float Value;
    }

    struct Entry
    {
        internal ulong Key;
        internal float Value;
    }

    readonly Entry[] table;
    readonly int mask;

    public DragPowCache(int size)
    {
        if (size < 1 || (size & (size - 1)) != 0) throw new ArgumentOutOfRangeException("size");
        table = new Entry[size];
        mask = size - 1;
        // A zero-initialized key represents +0 raised to +0.
        for (int i = 0; i < size; i++) table[i].Value = 1f;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public float Evaluate(float basis, float exponent)
    {
        uint a = ToWord(basis), b = ToWord(exponent);
        ulong key = a | ((ulong)b << 32);
        uint hash = unchecked(a * 0x9e3779b9u);
        int slot = (int)(hash ^ (hash >> 16)) & mask;
        Entry entry = table[slot];
        if (entry.Key == key) return entry.Value;
        return Miss(basis, exponent, slot, key);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    float Miss(float basis, float exponent, int slot, ulong key)
    {
        float value = Mathf.Pow(basis, exponent);
        table[slot] = new Entry { Key = key, Value = value };
        return value;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static uint ToWord(float value) { return new FloatWord { Value = value }.Word; }
}
