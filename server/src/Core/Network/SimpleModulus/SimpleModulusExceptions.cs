// <copyright file="SimpleModulusExceptions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network.SimpleModulus;

/// <summary>
/// Exception raised when a decrypted SimpleModulus block fails its trailer checksum check.
/// </summary>
public sealed class InvalidBlockChecksumException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="InvalidBlockChecksumException"/> class.</summary>
    /// <param name="actualChecksum">Checksum byte carried in the trailer.</param>
    /// <param name="expectedChecksum">Computed checksum byte.</param>
    public InvalidBlockChecksumException(byte actualChecksum, byte expectedChecksum)
        : base($"Invalid SimpleModulus block checksum: actual=0x{actualChecksum:X2}, expected=0x{expectedChecksum:X2}.")
    {
        this.ActualChecksum = actualChecksum;
        this.ExpectedChecksum = expectedChecksum;
    }

    /// <summary>Gets the checksum byte carried in the encrypted trailer.</summary>
    public byte ActualChecksum { get; }

    /// <summary>Gets the checksum computed from the decrypted block bytes.</summary>
    public byte ExpectedChecksum { get; }
}

/// <summary>
/// Exception raised when a SimpleModulus packet or block reports an invalid payload size.
/// </summary>
public sealed class InvalidBlockSizeException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="InvalidBlockSizeException"/> class.</summary>
    /// <param name="actualSize">Decoded or observed size.</param>
    /// <param name="maximumSize">Maximum allowed size.</param>
    public InvalidBlockSizeException(int actualSize, int maximumSize)
        : base($"Invalid SimpleModulus block size {actualSize} (maximum {maximumSize}).")
    {
        this.ActualSize = actualSize;
        this.MaximumSize = maximumSize;
    }

    /// <summary>Initializes a new instance of the <see cref="InvalidBlockSizeException"/> class.</summary>
    /// <param name="message">Diagnostic message.</param>
    public InvalidBlockSizeException(string message)
        : base(message)
    {
    }

    /// <summary>Gets the invalid size reported by the block.</summary>
    public int ActualSize { get; }

    /// <summary>Gets the upper bound enforced for the block.</summary>
    public int MaximumSize { get; }
}

/// <summary>
/// Exception raised when a decrypted SimpleModulus packet counter does not match the expected sequence value.
/// </summary>
public sealed class InvalidPacketCounterException : Exception
{
    /// <summary>Initializes a new instance of the <see cref="InvalidPacketCounterException"/> class.</summary>
    /// <param name="actual">Counter byte carried in the packet.</param>
    /// <param name="expected">Expected counter value.</param>
    public InvalidPacketCounterException(int actual, int expected)
        : base($"Invalid SimpleModulus packet counter: actual={actual}, expected={expected}.")
    {
        this.Actual = actual;
        this.Expected = expected;
    }

    /// <summary>Gets the counter value decoded from the packet.</summary>
    public int Actual { get; }

    /// <summary>Gets the expected counter value.</summary>
    public int Expected { get; }
}
