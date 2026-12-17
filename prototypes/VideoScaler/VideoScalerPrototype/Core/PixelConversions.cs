// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License.

using System;

namespace VideoScalerPrototype.Core;

internal static class PixelConversions
{
    public static void BgraToBgr(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (source.Length % 4 != 0 || destination.Length != checked(source.Length / 4 * 3))
        {
            throw new ArgumentException("BGRA and BGR buffers must describe the same number of pixels.");
        }

        for (int input = 0, output = 0; input < source.Length; input += 4, output += 3)
        {
            source.Slice(input, 3).CopyTo(destination.Slice(output, 3));
        }
    }

    public static void BgrToOpaqueBgra(ReadOnlySpan<byte> source, Span<byte> destination)
    {
        if (source.Length % 3 != 0 || destination.Length != checked(source.Length / 3 * 4))
        {
            throw new ArgumentException("BGR and BGRA buffers must describe the same number of pixels.");
        }

        for (int input = 0, output = 0; input < source.Length; input += 3, output += 4)
        {
            source.Slice(input, 3).CopyTo(destination.Slice(output, 3));
            destination[output + 3] = 255;
        }
    }
}