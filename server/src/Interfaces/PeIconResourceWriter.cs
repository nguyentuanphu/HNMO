// <copyright file="PeIconResourceWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

/// <summary>
/// Pure-C# cross-platform PE32/PE32+ <c>.rsrc</c> icon resource writer and reader (works identically
/// on Windows and Linux with zero external tools). Also provides the single shared lookup for
/// <c>HNMO.HostStart.exe</c> across package layouts.
/// </summary>
public static class PeIconResourceWriter
{
    private const ushort ResourceTypeIcon = 3;
    private const ushort ResourceTypeGroupIcon = 14;
    private const ushort DefaultIconGroupId = 32512;

    /// <summary>
    /// Finds the packaged <c>HNMO.HostStart.exe</c> base stub from either <c>web/</c> or <c>server/</c>
    /// (including sibling <c>../web/player-stub/</c> layout used by the AdminPanel).
    /// </summary>
    public static string? ResolveBaseStubPath(string baseDirectory)
    {
        if (string.IsNullOrWhiteSpace(baseDirectory))
        {
            return null;
        }

        var candidates = new[]
        {
            Path.Combine(baseDirectory, "player-stub", "HNMO.HostStart.exe"),
            Path.Combine(baseDirectory, "web", "player-stub", "HNMO.HostStart.exe"),
            Path.Combine(baseDirectory, "..", "web", "player-stub", "HNMO.HostStart.exe"),
            Path.Combine(baseDirectory, "app", "player-stub", "HNMO.HostStart.exe"),
            Path.Combine(baseDirectory, "app", "web", "player-stub", "HNMO.HostStart.exe"),
            Path.Combine(baseDirectory, "HNMO.HostStart.exe"),
        };

        foreach (var candidate in candidates)
        {
            var full = Path.GetFullPath(candidate);
            if (File.Exists(full))
            {
                return full;
            }
        }

        return null;
    }

    /// <summary>Represents one parsed image frame extracted from a <c>.ico</c> file or PE <c>RT_ICON</c> table.</summary>
    public sealed record IconFrame(byte WidthByte, byte HeightByte, byte ColorCount, ushort Planes, ushort BitCount, byte[] Data);

    /// <summary>Parses a Windows <c>.ico</c> file into its individual image frames.</summary>
    public static IReadOnlyList<IconFrame> ParseIco(ReadOnlySpan<byte> icoBytes)
    {
        if (icoBytes.Length < 6)
        {
            throw new InvalidDataException("ICO payload is too short.");
        }

        var reserved = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(0, 2));
        var type = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(2, 2));
        var count = BinaryPrimitives.ReadUInt16LittleEndian(icoBytes.Slice(4, 2));
        if (reserved != 0 || type != 1 || count == 0)
        {
            throw new InvalidDataException("Invalid ICO header.");
        }

        if (icoBytes.Length < 6 + (count * 16))
        {
            throw new InvalidDataException("Truncated ICO directory.");
        }

        var frames = new List<IconFrame>(count);
        for (var i = 0; i < count; i++)
        {
            var entry = icoBytes.Slice(6 + (i * 16), 16);
            var w = entry[0];
            var h = entry[1];
            var cc = entry[2];
            var planes = BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(4, 2));
            var bpp = BinaryPrimitives.ReadUInt16LittleEndian(entry.Slice(6, 2));
            var size = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(8, 4));
            var offset = BinaryPrimitives.ReadUInt32LittleEndian(entry.Slice(12, 4));
            if (size == 0 || (ulong)offset + size > (ulong)icoBytes.Length)
            {
                throw new InvalidDataException($"Invalid ICO frame {i} bounds.");
            }

            frames.Add(new IconFrame(w, h, cc, planes == 0 ? (ushort)1 : planes, bpp == 0 ? (ushort)32 : bpp, icoBytes.Slice((int)offset, (int)size).ToArray()));
        }

        return frames;
    }

    /// <summary>
    /// Replaces <c>RT_ICON</c> (type 3) and <c>RT_GROUP_ICON</c> (type 14) inside a PE32/PE32+ image
    /// with the frames from <paramref name="icoBytes"/>, preserving all other resources (e.g. manifest,
    /// version info) intact and updating the PE checksum.
    /// </summary>
    public static byte[] ReplaceIconResource(byte[] peBytes, ReadOnlySpan<byte> icoBytes)
    {
        ArgumentNullException.ThrowIfNull(peBytes);
        var frames = ParseIco(icoBytes);

        var pe = ParsePeHeaders(peBytes);
        var existingEntries = ReadExistingResourceEntries(peBytes, pe);

        // Preserve every resource except RT_ICON and RT_GROUP_ICON.
        ushort groupIconId = DefaultIconGroupId;
        var kept = new List<ResEntry>();
        foreach (var entry in existingEntries)
        {
            if (entry.TypeId == ResourceTypeIcon)
            {
                continue;
            }

            if (entry.TypeId == ResourceTypeGroupIcon)
            {
                groupIconId = entry.NameId;
                continue;
            }

            kept.Add(entry);
        }

        // Add RT_ICON entries (IDs 1..N).
        for (var i = 0; i < frames.Count; i++)
        {
            kept.Add(new ResEntry(ResourceTypeIcon, (ushort)(i + 1), 0, frames[i].Data));
        }

        // Add RT_GROUP_ICON entry referencing IDs 1..N.
        var groupBytes = new byte[6 + (frames.Count * 14)];
        BinaryPrimitives.WriteUInt16LittleEndian(groupBytes.AsSpan(0, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(groupBytes.AsSpan(2, 2), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(groupBytes.AsSpan(4, 2), (ushort)frames.Count);
        for (var i = 0; i < frames.Count; i++)
        {
            var f = frames[i];
            var off = 6 + (i * 14);
            groupBytes[off + 0] = f.WidthByte;
            groupBytes[off + 1] = f.HeightByte;
            groupBytes[off + 2] = f.ColorCount;
            groupBytes[off + 3] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(groupBytes.AsSpan(off + 4, 2), f.Planes);
            BinaryPrimitives.WriteUInt16LittleEndian(groupBytes.AsSpan(off + 6, 2), f.BitCount);
            BinaryPrimitives.WriteUInt32LittleEndian(groupBytes.AsSpan(off + 8, 4), (uint)f.Data.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(groupBytes.AsSpan(off + 12, 2), (ushort)(i + 1));
        }

        kept.Add(new ResEntry(ResourceTypeGroupIcon, groupIconId, 0, groupBytes));

        // First try rewriting the existing .rsrc section directly in place (works without extra section header).
        var rsrcSecIndex = FindSectionIndexByRva(peBytes, pe, pe.RsrcRva);
        if (rsrcSecIndex >= 0)
        {
            var secHdrOff = pe.SectionTableOffset + (rsrcSecIndex * 40);
            var existingVirtAddr = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(secHdrOff + 12, 4));
            var existingRawSize = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(secHdrOff + 16, 4));
            var existingRawPtr = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(secHdrOff + 20, 4));

            var inPlacePayload = BuildResourceSection(kept, existingVirtAddr);
            if (inPlacePayload.Length <= existingRawSize)
            {
                var inPlaceResult = (byte[])peBytes.Clone();
                inPlaceResult.AsSpan((int)existingRawPtr, (int)existingRawSize).Clear();
                Buffer.BlockCopy(inPlacePayload, 0, inPlaceResult, (int)existingRawPtr, inPlacePayload.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(inPlaceResult.AsSpan(secHdrOff + 8, 4), (uint)inPlacePayload.Length);
                BinaryPrimitives.WriteUInt32LittleEndian(inPlaceResult.AsSpan(pe.DataDirOffset + (2 * 8), 4), existingVirtAddr);
                BinaryPrimitives.WriteUInt32LittleEndian(inPlaceResult.AsSpan(pe.DataDirOffset + (2 * 8) + 4, 4), (uint)inPlacePayload.Length);
                UpdatePeChecksum(inPlaceResult, pe.OptionalHeaderOffset + 64);
                return inPlaceResult;
            }
        }

        // Otherwise append a new clean .rsrc2 section when header space permits.
        var newSecVirtualAddr = AlignUp(pe.SizeOfImage, pe.SectionAlignment);
        var newSecRawPtr = AlignUp((uint)peBytes.Length, pe.FileAlignment);
        var rsrcPayload = BuildResourceSection(kept, newSecVirtualAddr);
        var newSecRawSize = AlignUp((uint)rsrcPayload.Length, pe.FileAlignment);
        var newSecVirtualSize = (uint)rsrcPayload.Length;

        var result = new byte[newSecRawPtr + newSecRawSize];
        Buffer.BlockCopy(peBytes, 0, result, 0, peBytes.Length);
        Buffer.BlockCopy(rsrcPayload, 0, result, (int)newSecRawPtr, rsrcPayload.Length);

        // Append section header if space exists before SizeOfHeaders.
        var newSecHeaderOffset = pe.SectionTableOffset + (pe.NumberOfSections * 40);
        if (newSecHeaderOffset + 40 <= pe.SizeOfHeaders)
        {
            var hdr = result.AsSpan(newSecHeaderOffset, 40);
            hdr.Clear();
            System.Text.Encoding.ASCII.GetBytes(".rsrc2\0\0").CopyTo(hdr.Slice(0, 8));
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.Slice(8, 4), newSecVirtualSize);
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.Slice(12, 4), newSecVirtualAddr);
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.Slice(16, 4), newSecRawSize);
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.Slice(20, 4), newSecRawPtr);
            BinaryPrimitives.WriteUInt32LittleEndian(hdr.Slice(36, 4), 0x40000040); // CNT_INITIALIZED_DATA | MEM_READ

            BinaryPrimitives.WriteUInt16LittleEndian(result.AsSpan(pe.PeOffset + 6, 2), (ushort)(pe.NumberOfSections + 1));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(pe.OptionalHeaderOffset + 56, 4), AlignUp(newSecVirtualAddr + newSecVirtualSize, pe.SectionAlignment));
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(pe.DataDirOffset + (2 * 8), 4), newSecVirtualAddr);
            BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(pe.DataDirOffset + (2 * 8) + 4, 4), newSecVirtualSize);
        }
        else if (rsrcSecIndex >= 0 && rsrcSecIndex == pe.NumberOfSections - 2)
        {
            // .NET Framework PE layout (.text, .rsrc, .reloc) with tight headers: grow .rsrc and shift trailing .reloc.
            var secHdrOff = pe.SectionTableOffset + (rsrcSecIndex * 40);
            var existingVirtAddr = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(secHdrOff + 12, 4));
            var existingRawSize = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(secHdrOff + 16, 4));
            var existingRawPtr = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(secHdrOff + 20, 4));
            var relocHdrOff = pe.SectionTableOffset + ((rsrcSecIndex + 1) * 40);
            var relocVirtSize = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(relocHdrOff + 8, 4));
            var relocRawSize = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(relocHdrOff + 16, 4));
            var relocRawPtr = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(relocHdrOff + 20, 4));

            var grownPayload = BuildResourceSection(kept, existingVirtAddr);
            var grownRawSize = AlignUp((uint)grownPayload.Length, pe.FileAlignment);
            var newRelocRawPtr = existingRawPtr + grownRawSize;
            var newRelocVirtAddr = AlignUp(existingVirtAddr + (uint)grownPayload.Length, pe.SectionAlignment);

            var grownResult = new byte[newRelocRawPtr + relocRawSize];
            Buffer.BlockCopy(peBytes, 0, grownResult, 0, (int)existingRawPtr);
            Buffer.BlockCopy(grownPayload, 0, grownResult, (int)existingRawPtr, grownPayload.Length);
            Buffer.BlockCopy(peBytes, (int)relocRawPtr, grownResult, (int)newRelocRawPtr, (int)relocRawSize);

            // Update .rsrc header & DataDirectory[2].
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(secHdrOff + 8, 4), (uint)grownPayload.Length);
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(secHdrOff + 16, 4), grownRawSize);
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(pe.DataDirOffset + (2 * 8), 4), existingVirtAddr);
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(pe.DataDirOffset + (2 * 8) + 4, 4), (uint)grownPayload.Length);

            // Update .reloc header & BaseReloc DataDirectory[5].
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(relocHdrOff + 12, 4), newRelocVirtAddr);
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(relocHdrOff + 20, 4), newRelocRawPtr);
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(pe.DataDirOffset + (5 * 8), 4), newRelocVirtAddr);
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(pe.DataDirOffset + (5 * 8) + 4, 4), relocVirtSize);

            // Update SizeOfImage.
            BinaryPrimitives.WriteUInt32LittleEndian(grownResult.AsSpan(pe.OptionalHeaderOffset + 56, 4), AlignUp(newRelocVirtAddr + relocVirtSize, pe.SectionAlignment));
            UpdatePeChecksum(grownResult, pe.OptionalHeaderOffset + 64);
            return grownResult;
        }
        else
        {
            throw new InvalidOperationException("PE header table has no space for an additional resource section.");
        }

        UpdatePeChecksum(result, pe.OptionalHeaderOffset + 64);
        return result;
    }

    private static int FindSectionIndexByRva(byte[] peBytes, PeInfo pe, uint rva)
    {
        if (rva == 0)
        {
            return -1;
        }

        for (var i = 0; i < pe.NumberOfSections; i++)
        {
            var sec = peBytes.AsSpan(pe.SectionTableOffset + (i * 40), 40);
            var virtSize = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(8, 4));
            var virtAddr = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(12, 4));
            var rawSize = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(16, 4));
            var spanSize = Math.Max(virtSize, rawSize);
            if (rva >= virtAddr && rva < virtAddr + spanSize)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Reads all <c>RT_ICON</c> (type 3) payloads back from a PE32/PE32+ image for verification.</summary>
    public static IReadOnlyList<byte[]> ReadIconsFromPe(byte[] peBytes)
    {
        ArgumentNullException.ThrowIfNull(peBytes);
        var pe = ParsePeHeaders(peBytes);
        var entries = ReadExistingResourceEntries(peBytes, pe);
        return entries
            .Where(e => e.TypeId == ResourceTypeIcon)
            .OrderBy(e => e.NameId)
            .Select(e => e.Data)
            .ToArray();
    }

    /// <summary>Recomputes and writes the standard PE optional header checksum.</summary>
    public static void UpdatePeChecksum(byte[] peBytes, int checksumOffset)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(peBytes.AsSpan(checksumOffset, 4), 0);
        ulong sum = 0;
        var limit = peBytes.Length;
        for (var i = 0; i < limit; i += 2)
        {
            ushort word = i + 1 < limit
                ? BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(i, 2))
                : peBytes[i];
            sum += word;
            sum = (sum & 0xFFFF) + (sum >> 16);
        }

        sum = (sum & 0xFFFF) + (sum >> 16);
        BinaryPrimitives.WriteUInt32LittleEndian(peBytes.AsSpan(checksumOffset, 4), (uint)(sum + (ulong)limit));
    }

    private sealed record PeInfo(
        int PeOffset,
        ushort NumberOfSections,
        int OptionalHeaderOffset,
        int DataDirOffset,
        int SectionTableOffset,
        uint SectionAlignment,
        uint FileAlignment,
        uint SizeOfImage,
        uint SizeOfHeaders,
        uint RsrcRva,
        uint RsrcSize);

    private sealed record ResEntry(ushort TypeId, ushort NameId, ushort LangId, byte[] Data);

    private static PeInfo ParsePeHeaders(byte[] peBytes)
    {
        if (peBytes.Length < 0x40 || peBytes[0] != (byte)'M' || peBytes[1] != (byte)'Z')
        {
            throw new InvalidDataException("Not a valid MZ/PE executable.");
        }

        var peOffset = BinaryPrimitives.ReadInt32LittleEndian(peBytes.AsSpan(0x3C, 4));
        if (peOffset <= 0 || peOffset + 24 > peBytes.Length
            || peBytes[peOffset] != (byte)'P' || peBytes[peOffset + 1] != (byte)'E'
            || peBytes[peOffset + 2] != 0 || peBytes[peOffset + 3] != 0)
        {
            throw new InvalidDataException("Invalid PE signature.");
        }

        var numSections = BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(peOffset + 6, 2));
        var optHeaderSize = BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(peOffset + 20, 2));
        var optOffset = peOffset + 24;
        var magic = BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(optOffset, 2));
        var isPe32Plus = magic == 0x20B;
        if (magic != 0x10B && !isPe32Plus)
        {
            throw new InvalidDataException($"Unsupported PE optional header magic 0x{magic:X}.");
        }

        var secAlign = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(optOffset + 32, 4));
        var fileAlign = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(optOffset + 36, 4));
        var sizeOfImage = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(optOffset + 56, 4));
        var sizeOfHeaders = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(optOffset + 60, 4));
        var dataDirOffset = optOffset + (isPe32Plus ? 112 : 96);
        var rsrcRva = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(dataDirOffset + (2 * 8), 4));
        var rsrcSize = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(dataDirOffset + (2 * 8) + 4, 4));
        var sectionTableOffset = optOffset + optHeaderSize;

        return new PeInfo(peOffset, numSections, optOffset, dataDirOffset, sectionTableOffset, secAlign, fileAlign, sizeOfImage, sizeOfHeaders, rsrcRva, rsrcSize);
    }

    private static int RvaToFileOffset(byte[] peBytes, PeInfo pe, uint rva)
    {
        for (var i = 0; i < pe.NumberOfSections; i++)
        {
            var sec = peBytes.AsSpan(pe.SectionTableOffset + (i * 40), 40);
            var virtSize = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(8, 4));
            var virtAddr = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(12, 4));
            var rawSize = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(16, 4));
            var rawPtr = BinaryPrimitives.ReadUInt32LittleEndian(sec.Slice(20, 4));
            var spanSize = Math.Max(virtSize, rawSize);
            if (rva >= virtAddr && rva < virtAddr + spanSize)
            {
                return (int)(rawPtr + (rva - virtAddr));
            }
        }

        throw new InvalidDataException($"RVA 0x{rva:X} does not map to any PE section.");
    }

    private static List<ResEntry> ReadExistingResourceEntries(byte[] peBytes, PeInfo pe)
    {
        var entries = new List<ResEntry>();
        if (pe.RsrcRva == 0 || pe.RsrcSize == 0)
        {
            return entries;
        }

        var rsrcBase = RvaToFileOffset(peBytes, pe, pe.RsrcRva);
        var (typeNamed, typeId) = ReadDirCounts(peBytes, rsrcBase);
        for (var i = typeNamed; i < typeNamed + typeId; i++)
        {
            var (tId, tVal) = ReadDirEntry(peBytes, rsrcBase + 16 + (i * 8));
            if ((tVal & 0x80000000u) == 0)
            {
                continue;
            }

            var nameDirOff = rsrcBase + (int)(tVal & 0x7FFFFFFFu);
            var (nNamed, nId) = ReadDirCounts(peBytes, nameDirOff);
            for (var j = nNamed; j < nNamed + nId; j++)
            {
                var (nEntryId, nVal) = ReadDirEntry(peBytes, nameDirOff + 16 + (j * 8));
                if ((nVal & 0x80000000u) == 0)
                {
                    continue;
                }

                var langDirOff = rsrcBase + (int)(nVal & 0x7FFFFFFFu);
                var (lNamed, lId) = ReadDirCounts(peBytes, langDirOff);
                for (var k = lNamed; k < lNamed + lId; k++)
                {
                    var (lEntryId, lVal) = ReadDirEntry(peBytes, langDirOff + 16 + (k * 8));
                    if ((lVal & 0x80000000u) != 0)
                    {
                        continue;
                    }

                    var dataEntryOff = rsrcBase + (int)lVal;
                    if (dataEntryOff < 0 || dataEntryOff + 8 > peBytes.Length)
                    {
                        throw new InvalidDataException("Resource data entry exceeds PE bounds.");
                    }

                    var dataRva = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(dataEntryOff, 4));
                    var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(dataEntryOff + 4, 4));
                    var dataFileOff = RvaToFileOffset(peBytes, pe, dataRva);
                    if (dataFileOff < 0 || (ulong)dataFileOff + dataSize > (ulong)peBytes.Length)
                    {
                        throw new InvalidDataException("Resource payload exceeds PE bounds.");
                    }

                    var data = peBytes.AsSpan(dataFileOff, (int)dataSize).ToArray();
                    entries.Add(new ResEntry((ushort)tId, (ushort)nEntryId, (ushort)lEntryId, data));
                }
            }
        }

        return entries;
    }

    private static (int Named, int Id) ReadDirCounts(byte[] peBytes, int offset)
    {
        if (offset < 0 || offset + 16 > peBytes.Length)
        {
            throw new InvalidDataException("Resource directory header exceeds PE bounds.");
        }

        var named = BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(offset + 12, 2));
        var id = BinaryPrimitives.ReadUInt16LittleEndian(peBytes.AsSpan(offset + 14, 2));
        return (named, id);
    }

    private static (uint Id, uint OffsetToData) ReadDirEntry(byte[] peBytes, int offset)
    {
        if (offset < 0 || offset + 8 > peBytes.Length)
        {
            throw new InvalidDataException("Resource directory entry exceeds PE bounds.");
        }

        var id = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(offset, 4));
        var val = BinaryPrimitives.ReadUInt32LittleEndian(peBytes.AsSpan(offset + 4, 4));
        return (id, val);
    }

    private static byte[] BuildResourceSection(List<ResEntry> entries, uint sectionBaseRva)
    {
        var byType = entries
            .GroupBy(e => e.TypeId)
            .OrderBy(g => g.Key)
            .ToArray();

        // Pass 1: compute offsets for Type dir, Name dirs, Lang dirs, DataEntry structs, and payloads.
        var cursor = 16 + (byType.Length * 8);
        var nameDirOffsets = new Dictionary<ushort, int>();
        var langDirOffsets = new Dictionary<(ushort, ushort), int>();
        var dataEntryOffsets = new Dictionary<ResEntry, int>();

        foreach (var typeGroup in byType)
        {
            var names = typeGroup.GroupBy(e => e.NameId).OrderBy(g => g.Key).ToArray();
            nameDirOffsets[typeGroup.Key] = cursor;
            cursor += 16 + (names.Length * 8);
        }

        foreach (var typeGroup in byType)
        {
            var names = typeGroup.GroupBy(e => e.NameId).OrderBy(g => g.Key).ToArray();
            foreach (var nameGroup in names)
            {
                var langs = nameGroup.OrderBy(e => e.LangId).ToArray();
                langDirOffsets[(typeGroup.Key, nameGroup.Key)] = cursor;
                cursor += 16 + (langs.Length * 8);
            }
        }

        foreach (var entry in entries)
        {
            dataEntryOffsets[entry] = cursor;
            cursor += 16;
        }

        var payloadOffsets = new Dictionary<ResEntry, int>();
        foreach (var entry in entries)
        {
            cursor = (int)AlignUp((uint)cursor, 4);
            payloadOffsets[entry] = cursor;
            cursor += entry.Data.Length;
        }

        var buffer = new byte[AlignUp((uint)cursor, 4)];

        // Root Type directory.
        WriteDirHeader(buffer, 0, byType.Length);
        for (var i = 0; i < byType.Length; i++)
        {
            var tId = byType[i].Key;
            WriteDirEntry(buffer, 16 + (i * 8), tId, (uint)nameDirOffsets[tId] | 0x80000000u);

            var names = byType[i].GroupBy(e => e.NameId).OrderBy(g => g.Key).ToArray();
            var nDirOff = nameDirOffsets[tId];
            WriteDirHeader(buffer, nDirOff, names.Length);
            for (var j = 0; j < names.Length; j++)
            {
                var nId = names[j].Key;
                WriteDirEntry(buffer, nDirOff + 16 + (j * 8), nId, (uint)langDirOffsets[(tId, nId)] | 0x80000000u);

                var langs = names[j].OrderBy(e => e.LangId).ToArray();
                var lDirOff = langDirOffsets[(tId, nId)];
                WriteDirHeader(buffer, lDirOff, langs.Length);
                for (var k = 0; k < langs.Length; k++)
                {
                    var item = langs[k];
                    WriteDirEntry(buffer, lDirOff + 16 + (k * 8), item.LangId, (uint)dataEntryOffsets[item]);

                    var dOff = dataEntryOffsets[item];
                    var pOff = payloadOffsets[item];
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(dOff, 4), sectionBaseRva + (uint)pOff);
                    BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(dOff + 4, 4), (uint)item.Data.Length);
                    Buffer.BlockCopy(item.Data, 0, buffer, pOff, item.Data.Length);
                }
            }
        }

        return buffer;
    }

    private static void WriteDirHeader(byte[] buffer, int offset, int idEntryCount)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset + 12, 2), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(buffer.AsSpan(offset + 14, 2), (ushort)idEntryCount);
    }

    private static void WriteDirEntry(byte[] buffer, int offset, uint id, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset, 4), id);
        BinaryPrimitives.WriteUInt32LittleEndian(buffer.AsSpan(offset + 4, 4), value);
    }

    private static uint AlignUp(uint value, uint alignment)
    {
        if (alignment <= 1)
        {
            return value;
        }

        var rem = value % alignment;
        return rem == 0 ? value : value + (alignment - rem);
    }
}
