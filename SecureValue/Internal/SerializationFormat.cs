#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace SecureValue
{
	/// <summary>
	/// Packs 64-bit cell words into uint pairs for serializers without 64-bit
	/// integers (Unity). The MAC tag travels along, so save tampering still throws.
	/// </summary>
	internal static class SerializationFormat
	{
		internal static uint[] Pack(ReadOnlySpan<ulong> words)
		{
			uint[] packed = new uint[words.Length * 2];
			PackInto(words, packed);
			return packed;
		}

		private static void PackInto(ReadOnlySpan<ulong> words, Span<uint> packed)
		{
			for (int i = 0; i < words.Length; i++)
			{
				packed[2 * i] = (uint)words[i];
				packed[2 * i + 1] = (uint)(words[i] >> 32);
			}
		}

		internal static int PackedCopyLength(int count) =>
			checked((count + 2 + KeySet.WordCount) * 2);

		// A variable-length copy stores salt, ciphertext, tag, then its own fresh storage key.
		internal static void PackCopy(
			Span<uint> destination,
			ulong salt,
			ReadOnlySpan<ulong> ciphers,
			in KeySet processKeys,
			int? stringLength = null
		)
		{
			KeySet saveKey = Vault.NewStorageKey();
			KeySet storageKeys = Keys.Derive(salt, saveKey);
			WriteWord(destination, 0, salt);
			// Feed exactly the original tag input: ciphertext, a zero slot and
			// the four storage key words. The destination may start on an odd uint.
			ulong acc = storageKeys.K0;
			for (int i = 0; i < ciphers.Length; i++)
			{
				ulong cipher = Vault.SealWord(Vault.OpenWord(ciphers[i], processKeys), storageKeys);
				WriteWord(destination, i + 1, cipher);
				acc = Mac.Append(acc, cipher, i, storageKeys.K3);
			}
			int count = ciphers.Length;
			acc = Mac.Append(acc, 0, count, storageKeys.K3);
			Span<ulong> keyWords = stackalloc ulong[KeySet.WordCount];
			saveKey.CopyTo(keyWords);
			for (int i = 0; i < keyWords.Length; i++)
			{
				WriteWord(destination, count + 2 + i, keyWords[i]);
				acc = Mac.Append(acc, keyWords[i], count + 1 + i, storageKeys.K3);
			}
			uint tag = Mac.Finish(acc, storageKeys.K3);
			destination[2 * (count + 1)] = tag;
			destination[2 * (count + 1) + 1] = stringLength.HasValue
				? LengthTag(stringLength.Value, tag, storageKeys)
				: 0;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void WriteWord(Span<uint> dest, int index, ulong value)
		{
			dest[2 * index] = (uint)value;
			dest[2 * index + 1] = (uint)(value >> 32);
		}

		internal static uint LengthTag(int length, uint storageTag, in KeySet keys) =>
			Vault.ComputeTag((ulong)(uint)length, storageTag, keys) | 1U;

		internal static bool TryUnpack(uint[]? packed, Span<ulong> words)
		{
			if (packed == null || packed.Length != words.Length * 2)
			{
				return false;
			}
			for (int i = 0; i < words.Length; i++)
			{
				words[i] = packed[2 * i] | (ulong)packed[2 * i + 1] << 32;
			}
			return true;
		}
	}
}
