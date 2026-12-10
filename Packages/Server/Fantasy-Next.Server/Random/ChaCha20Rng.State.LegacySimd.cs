#if NET5_0_OR_GREATER && !NET9_0_OR_GREATER
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

// ReSharper disable ALL

namespace Fantasy.Randoms
{
    public sealed partial class ChaCha20Rng
    {
        private partial struct State
        {
#if NET5_0_OR_GREATER && !NET9_0_OR_GREATER
            /// <summary>
            ///     Executes the 20 rounds of one ChaCha20 block.
            /// </summary>
            /// <param name="row0">The constants row.</param>
            /// <param name="row1">The first key row.</param>
            /// <param name="row2">The second key row.</param>
            /// <param name="row3">The counter and stream row.</param>
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            private static void RunLegacyRounds(ref Vector128<uint> row0, ref Vector128<uint> row1, ref Vector128<uint> row2, ref Vector128<uint> row3)
            {
                const byte shift7 = 7, shift8 = 8, shift12 = 12, shift16 = 16, shift20 = 20, shift24 = 24, shift25 = 25;
                var a = row0;
                var b = row1;
                var c = row2;
                var d = row3;
                if (Sse2.IsSupported)
                {
                    const byte rotateOne = 0x39, rotateTwo = 0x4E, rotateThree = 0x93;
                    var mask16 = Vector128.Create(0x01000302U, 0x05040706U, 0x09080B0AU, 0x0D0C0F0EU).AsByte();
                    var mask8 = Vector128.Create(0x02010003U, 0x06050407U, 0x0A09080BU, 0x0E0D0C0FU).AsByte();
                    for (var round = 0; round < 20; round = unchecked(round + 1))
                    {
                        a = Sse2.Add(a, b);
                        d = Sse2.Xor(d, a);
                        d = Ssse3.IsSupported ? Ssse3.Shuffle(d.AsByte(), mask16).AsUInt32() : Sse2.Or(Sse2.ShiftLeftLogical(d, shift16), Sse2.ShiftRightLogical(d, shift16));
                        c = Sse2.Add(c, d);
                        b = Sse2.Xor(b, c);
                        b = Sse2.Or(Sse2.ShiftLeftLogical(b, shift12), Sse2.ShiftRightLogical(b, shift20));
                        a = Sse2.Add(a, b);
                        d = Sse2.Xor(d, a);
                        d = Ssse3.IsSupported ? Ssse3.Shuffle(d.AsByte(), mask8).AsUInt32() : Sse2.Or(Sse2.ShiftLeftLogical(d, shift8), Sse2.ShiftRightLogical(d, shift24));
                        c = Sse2.Add(c, d);
                        b = Sse2.Xor(b, c);
                        b = Sse2.Or(Sse2.ShiftLeftLogical(b, shift7), Sse2.ShiftRightLogical(b, shift25));
                        c = Sse2.Shuffle(c, rotateTwo);
                        if (BinaryNumberHelpers.IsOddInteger(round))
                        {
                            b = Sse2.Shuffle(b, rotateThree);
                            d = Sse2.Shuffle(d, rotateOne);
                        }
                        else
                        {
                            b = Sse2.Shuffle(b, rotateOne);
                            d = Sse2.Shuffle(d, rotateThree);
                        }
                    }
                }
                else
                {
                    const byte rotateOne = 1, rotateTwo = 2, rotateThree = 3;
                    for (var round = 0; round < 20; round = unchecked(round + 1))
                    {
                        a = AdvSimd.Add(a, b);
                        d = AdvSimd.ReverseElement16(AdvSimd.Xor(d, a));
                        c = AdvSimd.Add(c, d);
                        b = AdvSimd.Xor(b, c);
                        b = AdvSimd.ShiftRightAndInsert(AdvSimd.ShiftLeftLogical(b, shift12), b, shift20);
                        a = AdvSimd.Add(a, b);
                        d = AdvSimd.Xor(d, a);
                        d = AdvSimd.ShiftRightAndInsert(AdvSimd.ShiftLeftLogical(d, shift8), d, shift24);
                        c = AdvSimd.Add(c, d);
                        b = AdvSimd.Xor(b, c);
                        b = AdvSimd.ShiftRightAndInsert(AdvSimd.ShiftLeftLogical(b, shift7), b, shift25);
                        c = AdvSimd.ExtractVector128(c, c, rotateTwo);
                        if (BinaryNumberHelpers.IsOddInteger(round))
                        {
                            b = AdvSimd.ExtractVector128(b, b, rotateThree);
                            d = AdvSimd.ExtractVector128(d, d, rotateOne);
                        }
                        else
                        {
                            b = AdvSimd.ExtractVector128(b, b, rotateOne);
                            d = AdvSimd.ExtractVector128(d, d, rotateThree);
                        }
                    }
                }

                row0 = a;
                row1 = b;
                row2 = c;
                row3 = d;
            }
#endif
        }
    }
}
