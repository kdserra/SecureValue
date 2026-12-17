#nullable enable
using System;
using System.Buffers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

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
			int count = ciphers.Length + 2 + KeySet.WordCount;
			ulong[]? rented = null;
			Span<ulong> words =
				count <= 128
					? stackalloc ulong[count]
					: (rented = ArrayPool<ulong>.Shared.Rent(count)).AsSpan(0, count);
			try
			{
				KeySet saveKey = Vault.NewStorageKey();
				KeySet storageKeys = Keys.Derive(salt, saveKey);
				words[0] = salt;
				for (int i = 0; i < ciphers.Length; i++)
					words[i + 1] = Vault.SealWord(
						Vault.OpenWord(ciphers[i], processKeys),
						storageKeys
					);

				// Authenticate the key words and a zero tag slot in the original order.
				int tagIndex = ciphers.Length + 1;
				words[tagIndex] = 0;
				saveKey.CopyTo(words.Slice(tagIndex + 1));
				uint tag = Vault.ComputeTag(words.Slice(1), storageKeys);
				words[tagIndex] = tag;
				if (stringLength.HasValue)
					words[tagIndex] |= (ulong)LengthTag(stringLength.Value, tag, storageKeys) << 32;
				PackInto(words, destination);
			}
			finally
			{
				if (rented != null)
				{
					CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(words));
					ArrayPool<ulong>.Shared.Return(rented);
				}
			}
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
