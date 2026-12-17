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

		// Mirror PackCopy. Keep the exact words we authenticated, so the caller's
		// mutable input is never read again between verification and re-encryption.
		internal static bool TryUnpackCopy(
			uint[] packed,
			int offset,
			Span<ulong> ciphers,
			out ulong salt,
			out KeySet processKeys,
			int? stringLength = null
		)
		{
			int count = ciphers.Length;
			salt = ReadWord(packed, offset);
			Span<ulong> key = stackalloc ulong[KeySet.WordCount];
			for (int i = 0; i < key.Length; i++)
				key[i] = ReadWord(packed, offset + 2 * (count + 2 + i));
			KeySet storageKeys = Keys.Derive(salt, KeySet.FromWords(key));
			ulong tagWord = ReadWord(packed, offset + 2 * (count + 1));
			ulong acc = storageKeys.K0;
			for (int i = 0; i < count; i++)
			{
				ulong word = ReadWord(packed, offset + 2 * (1 + i));
				ciphers[i] = word;
				acc = Mac.Append(acc, word, i, storageKeys.K3);
			}
			acc = Mac.Append(acc, 0, count, storageKeys.K3);
			for (int i = 0; i < key.Length; i++)
				acc = Mac.Append(acc, key[i], count + 1 + i, storageKeys.K3);
			// The upper half was zero before length authentication was introduced.
			uint lengthTag = (uint)(tagWord >> 32);
			if (
				Mac.Finish(acc, storageKeys.K3) != (uint)tagWord
				|| (!stringLength.HasValue && lengthTag != 0)
				|| (
					stringLength.HasValue
					&& lengthTag != 0
					&& lengthTag != LengthTag(stringLength.Value, (uint)tagWord, storageKeys)
				)
			)
			{
				processKeys = default;
				return false;
			}
			processKeys = Vault.DeriveProcessKeys(salt);
			for (int i = 0; i < count; i++)
				ciphers[i] = Vault.SealWord(Vault.OpenWord(ciphers[i], storageKeys), processKeys);
			return true;
		}

		// Independently authenticated halves can still come from different saves.
		// Compare the verified words without materializing plaintext buffers.
		internal static void EnsureSameValue(
			ReadOnlySpan<ulong> a,
			ulong saltA,
			in KeySet keysA,
			ReadOnlySpan<ulong> b,
			ulong saltB,
			in KeySet keysB
		)
		{
			ulong difference = 0;
			for (int i = 0; i < a.Length; i++)
			{
				ulong first = Vault.OpenWord(a[i], keysA) ^ Vault.MixStream(saltA, (ulong)i);
				ulong second = Vault.OpenWord(b[i], keysB) ^ Vault.MixStream(saltB, (ulong)i);
				difference |= first ^ second;
			}
			if (difference != 0)
				Vault.ThrowTampered();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong ReadWord(uint[] packed, int offset) =>
			packed[offset] | ((ulong)packed[offset + 1] << 32);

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
