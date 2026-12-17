using MonoMod.Core.Platforms;
using MonoMod.Core.Utils;
using MonoMod.Utils;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using Xunit;

namespace MonoMod.UnitTest.Core
{
    public class Arm64InstantiatingStub
    {
        private const long Target = 0x1234_5678_9ab0;

        // Writes the stub the way CoreCLR's StubLinkerCPU::EmitComputedInstantiatingMethodStub does, so it runs on every architecture.
        private static byte[] EmitStub(int shifts, ulong context, bool indirect, long data)
        {
            var code = new List<uint>();
            for (var i = shifts; i > 0; i--)
                code.Add(0xaa0003e0 | ((uint)(i - 1) << 16) | (uint)i); // mov x(i), x(i-1)

            var shift = 0u;
            do
            {
                code.Add((shift == 0 ? 0xd2800000 : 0xf2800000) | (shift << 21) | ((uint)(context & 0xffff) << 5)); // movz/movk x0
                shift++;
            }
            while ((context >>= 16) != 0);

            var branchWords = indirect ? 3 : 2;
            var dataWord = (code.Count + branchWords + 1) & ~1;
            code.Add(0x58000010 | ((uint)(dataWord - code.Count) << 5)); // ldr x16, DATA
            if (indirect)
                code.Add(0xf9400210); // ldr x16, [x16]
            code.Add(0xd61f0200); // br x16
            if (code.Count < dataWord)
                code.Add(0xd503201f);

            return code.SelectMany(BitConverter.GetBytes).Concat(BitConverter.GetBytes(data)).ToArray();
        }

        [Fact]
        public void EveryFormResolvesToItsTarget()
        {
            if (PlatformDetection.Runtime is not (RuntimeKind.Framework or RuntimeKind.CoreCLR) || IntPtr.Size != 8)
                return;

            var thunks = (BytePatternCollection)typeof(PlatformTriple).Assembly
                .GetType("MonoMod.Core.Platforms.Architectures.Arm64Arch", throwOnError: true)!
                .GetMethod("CreateKnownMethodThunks", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, null)!;

            var slot = Marshal.AllocHGlobal(8);
            try
            {
                Marshal.WriteInt64(slot, Target);
                foreach (var context in new[] { 0x1230ul, 0x1234_5678ul, 0x1_0000_0000ul, 0x1_2345_6788ul, 0x12_3456_789a_bcd0ul })
                {
                    for (var shifts = 0; shifts <= 7; shifts++)
                    {
                        foreach (var indirect in new[] { false, true })
                        {
                            var stub = EmitStub(shifts, context, indirect, indirect ? (long)slot : Target);
                            Assert.True(thunks.TryFindMatch(stub, out var address, out var match, out var offset, out _),
                                $"no match: {shifts} moves, context 0x{context:x}, indirect {indirect}");
                            Assert.Equal(0, offset);
                            Assert.Equal((nint)Target, match!.AddressMeaning.ProcessAddress(0, offset, address));
                        }
                    }
                }
            }
            finally
            {
                Marshal.FreeHGlobal(slot);
            }
        }
    }
}
