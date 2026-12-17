#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace SecureValue
{
	/// <summary>
	/// Keyed MAC tag over ciphertext words, stored inline and checked on every
	/// read. Subkeys arrive derived; the tag derives nothing itself.
	/// </summary>
	internal static class Mac
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static ulong TagMix(ulong cipher, ulong key)
		{
			ulong z = cipher ^ key;
			z = (z ^ (z >> 33)) * 0xFF51AFD7ED558CCDUL;
			z = (z ^ (z >> 33)) * 0xC4CEB9FE1A85EC53UL;
			return z ^ (z >> 33);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void ComputePair(
			ulong[] a,
			ulong[] b,
			ulong accA,
			ulong accB,
			ulong keyA,
			ulong keyB,
			out uint tagA,
			out uint tagB
		)
		{
			// Each lane retains its own dependency chain. Interleave the two so
			// independent multiplies can overlap. Callers check matching lengths.
			for (int i = 0; i < a.Length; i++)
			{
				ulong index = (ulong)i * 0x9E3779B97F4A7C15UL;
				accA = TagMix(accA ^ a[i] ^ index, keyA);
				accB = TagMix(accB ^ b[i] ^ index, keyB);
			}
			tagA = Finish(accA, keyA);
			tagB = Finish(accB, keyB);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static void StringTags(
			int length,
			ulong[] a,
			ulong[] b,
			in KeySet keys,
			ulong k0B,
			ulong k3B,
			out uint tagA,
			out uint tagB
		) =>
			ComputePair(
				a,
				b,
				TagMix(keys.K0 ^ (ulong)length, keys.K3),
				TagMix(k0B ^ (ulong)length, k3B),
				keys.K3,
				k3B,
				out tagA,
				out tagB
			);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint ComputeTag(ulong cipher, ulong k3) => (uint)(TagMix(cipher, k3) >> 24);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint ComputeTag(ulong cipher, in KeySet rk) => ComputeTag(cipher, rk.K3);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint ComputeTag(ulong c0, ulong c1, ulong k3) =>
			(uint)(TagMix(TagMix(c0, k3) ^ c1, k3) >> 24);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint ComputeTag(ulong c0, ulong c1, in KeySet rk) =>
			ComputeTag(c0, c1, rk.K3);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static ulong Append(ulong acc, ulong cipher, int index, ulong k3) =>
			TagMix(acc ^ cipher ^ ((ulong)index * 0x9E3779B97F4A7C15UL), k3);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint Finish(ulong acc, ulong k3) => (uint)(TagMix(acc, k3) >> 24);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint ComputeTag(ReadOnlySpan<ulong> ciphers, in KeySet rk)
		{
			ulong acc = rk.K0;
			for (int i = 0; i < ciphers.Length; i++)
			{
				acc = Append(acc, ciphers[i], i, rk.K3);
			}
			return Finish(acc, rk.K3);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static uint ComputeTag(
			ulong prefix,
			ReadOnlySpan<ulong> ciphers,
			in KeySet rk,
			int firstIndex = 0
		)
		{
			ulong acc = TagMix(rk.K0 ^ prefix, rk.K3);
			for (int i = 0; i < ciphers.Length; i++)
			{
				acc = Append(acc, ciphers[i], i + firstIndex, rk.K3);
			}
			return Finish(acc, rk.K3);
		}
	}
}
