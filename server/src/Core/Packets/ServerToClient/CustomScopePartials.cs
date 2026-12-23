// <copyright file="CustomScopePartials.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#pragma warning disable SA1402 // File may only contain a single type
#pragma warning disable SA1649 // File name should match first type name

namespace HNMO.Network.Packets.ServerToClient;

using System;

/// <summary>
/// Variable-stride element indexing and <see cref="FinalSize"/> calculation for <see cref="AddCharactersToScope"/>.
/// </summary>
public readonly partial struct AddCharactersToScope
{
    private const int PayloadStartOffset = 5;
    private const int SizeWithoutEffects = 36;

    /// <summary>Gets the total wire byte count across all <see cref="CharacterCount"/> entries (<c>5</c> when zero).</summary>
    public int FinalSize => ScopeStrideNavigator.ComputeFinalByteSize(this._buffer.Span, this.CharacterCount, PayloadStartOffset, SizeWithoutEffects);

    /// <summary>Gets the <see cref="CharacterData"/> view at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based character index.</param>
    /// <returns>Element view starting at the entry's calculated byte offset.</returns>
    public CharacterData this[int index]
    {
        get
        {
            int entryOffset = ScopeStrideNavigator.LocateEntryOffset(this._buffer.Span, index, PayloadStartOffset, SizeWithoutEffects);
            return new CharacterData(this._buffer[entryOffset..], false);
        }
    }
}

/// <summary>
/// Variable-stride element indexing and <see cref="FinalSize"/> calculation for <see cref="AddCharactersToScopeRef"/>.
/// </summary>
public readonly ref partial struct AddCharactersToScopeRef
{
    private const int PayloadStartOffset = 5;
    private const int SizeWithoutEffects = 36;

    /// <summary>Gets the total wire byte count across all <see cref="CharacterCount"/> entries (<c>5</c> when zero).</summary>
    public int FinalSize => ScopeStrideNavigator.ComputeFinalByteSize(this._buffer, this.CharacterCount, PayloadStartOffset, SizeWithoutEffects);

    /// <summary>Gets the <see cref="CharacterDataRef"/> view at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based character index.</param>
    /// <returns>Element span view starting at the entry's calculated byte offset.</returns>
    public CharacterDataRef this[int index]
    {
        get
        {
            int entryOffset = ScopeStrideNavigator.LocateEntryOffset(this._buffer, index, PayloadStartOffset, SizeWithoutEffects);
            return new CharacterDataRef(this._buffer[entryOffset..], false);
        }
    }
}

/// <summary>
/// Variable-stride element indexing and <see cref="FinalSize"/> calculation for <see cref="AddSummonedMonstersToScope"/>
/// (<c>FIX-NOW-1</c>: <c>sizeWithoutEffects = 20</c>, <c>EffectCount</c> at entry offset <c>19</c>, <c>Effects</c> at <c>20</c>).
/// </summary>
public readonly partial struct AddSummonedMonstersToScope
{
    private const int PayloadStartOffset = 5;
    private const int SizeWithoutEffects = 20;

    /// <summary>Gets the total wire byte count across all <see cref="MonsterCount"/> entries (<c>5</c> when zero).</summary>
    public int FinalSize => ScopeStrideNavigator.ComputeFinalByteSize(this._buffer.Span, this.MonsterCount, PayloadStartOffset, SizeWithoutEffects);

    /// <summary>Gets the <see cref="SummonedMonsterData"/> view at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based summoned monster index.</param>
    /// <returns>Element view starting at the entry's calculated byte offset.</returns>
    public SummonedMonsterData this[int index]
    {
        get
        {
            int entryOffset = ScopeStrideNavigator.LocateEntryOffset(this._buffer.Span, index, PayloadStartOffset, SizeWithoutEffects);
            return new SummonedMonsterData(this._buffer[entryOffset..], false);
        }
    }
}

/// <summary>
/// Variable-stride element indexing and <see cref="FinalSize"/> calculation for <see cref="AddSummonedMonstersToScopeRef"/>
/// (<c>FIX-NOW-1</c>: <c>sizeWithoutEffects = 20</c>, <c>EffectCount</c> at entry offset <c>19</c>, <c>Effects</c> at <c>20</c>).
/// </summary>
public readonly ref partial struct AddSummonedMonstersToScopeRef
{
    private const int PayloadStartOffset = 5;
    private const int SizeWithoutEffects = 20;

    /// <summary>Gets the total wire byte count across all <see cref="MonsterCount"/> entries (<c>5</c> when zero).</summary>
    public int FinalSize => ScopeStrideNavigator.ComputeFinalByteSize(this._buffer, this.MonsterCount, PayloadStartOffset, SizeWithoutEffects);

    /// <summary>Gets the <see cref="SummonedMonsterDataRef"/> view at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based summoned monster index.</param>
    /// <returns>Element span view starting at the entry's calculated byte offset.</returns>
    public SummonedMonsterDataRef this[int index]
    {
        get
        {
            int entryOffset = ScopeStrideNavigator.LocateEntryOffset(this._buffer, index, PayloadStartOffset, SizeWithoutEffects);
            return new SummonedMonsterDataRef(this._buffer[entryOffset..], false);
        }
    }
}

/// <summary>
/// Variable-stride element indexing and <see cref="FinalSize"/> calculation for <see cref="AddTransformedCharactersToScope"/>.
/// </summary>
public readonly partial struct AddTransformedCharactersToScope
{
    private const int PayloadStartOffset = 5;
    private const int SizeWithoutEffects = 38;

    /// <summary>Gets the total wire byte count across all <see cref="CharacterCount"/> entries (<c>5</c> when zero).</summary>
    public int FinalSize => ScopeStrideNavigator.ComputeFinalByteSize(this._buffer.Span, this.CharacterCount, PayloadStartOffset, SizeWithoutEffects);

    /// <summary>Gets the <see cref="CharacterData"/> view at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based transformed character index.</param>
    /// <returns>Element view starting at the entry's calculated byte offset.</returns>
    public CharacterData this[int index]
    {
        get
        {
            int entryOffset = ScopeStrideNavigator.LocateEntryOffset(this._buffer.Span, index, PayloadStartOffset, SizeWithoutEffects);
            return new CharacterData(this._buffer[entryOffset..], false);
        }
    }
}

/// <summary>
/// Variable-stride element indexing and <see cref="FinalSize"/> calculation for <see cref="AddTransformedCharactersToScopeRef"/>.
/// </summary>
public readonly ref partial struct AddTransformedCharactersToScopeRef
{
    private const int PayloadStartOffset = 5;
    private const int SizeWithoutEffects = 38;

    /// <summary>Gets the total wire byte count across all <see cref="CharacterCount"/> entries (<c>5</c> when zero).</summary>
    public int FinalSize => ScopeStrideNavigator.ComputeFinalByteSize(this._buffer, this.CharacterCount, PayloadStartOffset, SizeWithoutEffects);

    /// <summary>Gets the <see cref="CharacterDataRef"/> view at <paramref name="index"/>.</summary>
    /// <param name="index">Zero-based transformed character index.</param>
    /// <returns>Element span view starting at the entry's calculated byte offset.</returns>
    public CharacterDataRef this[int index]
    {
        get
        {
            int entryOffset = ScopeStrideNavigator.LocateEntryOffset(this._buffer, index, PayloadStartOffset, SizeWithoutEffects);
            return new CharacterDataRef(this._buffer[entryOffset..], false);
        }
    }
}

/// <summary>
/// Bounds-checked stride walker shared by variable-effect scope packets.
/// </summary>
internal static class ScopeStrideNavigator
{
    public static int LocateEntryOffset(ReadOnlySpan<byte> frame, int targetIndex, int startOffset, int sizeWithoutEffects)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(targetIndex);
        int cursor = startOffset;
        int effectCountRelativePos = sizeWithoutEffects - 1;

        for (int step = 0; step < targetIndex; step++)
        {
            int countBytePos = cursor + effectCountRelativePos;
            if ((uint)countBytePos >= (uint)frame.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(targetIndex), targetIndex, "Scope packet truncated before EffectCount byte.");
            }

            int currentEffectCount = frame[countBytePos];
            cursor += sizeWithoutEffects + currentEffectCount;
            if ((uint)cursor > (uint)frame.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(targetIndex), targetIndex, "Scope packet entry stride exceeds buffer bounds.");
            }
        }

        if ((uint)cursor > (uint)frame.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(targetIndex), targetIndex, "Target entry offset exceeds packet bounds.");
        }

        return cursor;
    }

    public static int ComputeFinalByteSize(ReadOnlySpan<byte> frame, int entryCount, int startOffset, int sizeWithoutEffects)
    {
        if (entryCount <= 0)
        {
            return startOffset;
        }

        return LocateEntryOffset(frame, entryCount, startOffset, sizeWithoutEffects);
    }
}
