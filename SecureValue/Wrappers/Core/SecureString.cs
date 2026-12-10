#nullable enable
using System;
using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace SecureValue
{
	/// <summary>
	/// Memory-encrypted <see cref="string"/> value.
	/// </summary>
	[Serializable]
	public partial struct SecureString : ISecureSerialization
#if UNITY_5_3_OR_NEWER
			,
			UnityEngine.ISerializationCallbackReceiver
#endif
	{
		private ulong _salt;
		private ulong[] _ciphers;
		private uint _tag;
		private ulong _saltB;
		private ulong[] _ciphersB;
		private uint _tagB;
		private int _length;
		private StorageMode _mode;
		private ulong _w0;
		private ulong _w1;
		private ulong _w2;
		private ulong _w3;
		private ulong _w0B;
		private ulong _w1B;
		private ulong _w2B;
		private ulong _w3B;

		/// <summary>Inline 256-bit store capacity in characters (4 packed words).</summary>
		private const int InlineCapacity = 16;

		/// <summary>Where the payload lives. Short strings skip the heap entirely.</summary>
		private enum StorageMode : byte
		{
			Unassigned,
			Inline,
			Heap,
		}

		/// <summary>True when never assigned.</summary>
		public bool IsUnset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _mode == StorageMode.Unassigned;
		}

		/// <summary>
		/// True when the value lives in the inline store (at most 16 characters, never
		/// heap-allocated). Never throws: an unassigned value reports false. Useful for
		/// branching hot paths onto the zero-allocation shape (or asserting it).
		/// </summary>
		public bool IsInline
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _mode == StorageMode.Inline;
		}

		/// <summary>Gets the number of characters in the decrypted value. Returns 0 when never assigned.</summary>
		public int Length
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				if (_mode == StorageMode.Unassigned)
				{
					return 0;
				}
				if (!StoreIsCoherent())
				{
					Vault.ThrowTampered();
				}
				if (_mode == StorageMode.Heap && !HasValidHeapShape())
				{
					Vault.ThrowTampered();
				}
				return _length;
			}
		}

		/// <summary>True when the active store is coherent (mode matches its backing fields).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool StoreIsCoherent() =>
			_mode switch
			{
				StorageMode.Unassigned => false,
				StorageMode.Inline => _length >= 0 && _length <= InlineCapacity,
				StorageMode.Heap => _length > InlineCapacity
					&& _ciphers != null
					&& _ciphersB != null,
				_ => false,
			};

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int WordCountForLength(int length) =>
			length <= 0 ? 0 : ((length - 1) / 4) + 1;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool HasValidHeapShape() =>
			_mode == StorageMode.Heap
			&& _length > InlineCapacity
			&& _ciphers != null
			&& _ciphersB != null
			&& _ciphers.Length == WordCountForLength(_length)
			&& _ciphersB.Length == WordCountForLength(_length);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool CanStackDecrypt() =>
			StoreIsCoherent() && (_mode != StorageMode.Heap || HasValidHeapShape());

		uint[] ISecureSerialization.SaveToSerialized()
		{
			// Fail closed on doubly-corrupted values; a singly-corrupted value
			// exports as-is (raising) and heals on load. Saves never re-seal:
			// interface dispatch boxes the struct, so live healing would be lost.
			if (_mode == StorageMode.Unassigned)
			{
				return Array.Empty<uint>();
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			if (_mode == StorageMode.Heap)
			{
				VerifyOrThrow(_ciphers!, _salt, _tag, _ciphersB!, _saltB, _tagB);
				return PackHalves(_ciphers!, _salt, _ciphersB!, _saltB);
			}
			Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> b = stackalloc ulong[InlineCapacity / 4];
			CopyInlineWords(a, backup: false);
			CopyInlineWords(b, backup: true);
			VerifyInlineOrThrow(a, _salt, _tag, b, _saltB, _tagB);
			int cells = (_length + 3) / 4;
			return PackHalves(a.Slice(0, cells), _salt, b.Slice(0, cells), _saltB);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void VerifyOrThrow(
			ulong[] aCiphers,
			ulong aSalt,
			uint aTag,
			ulong[] bCiphers,
			ulong bSalt,
			uint bTag
		)
		{
			if (_length != 0)
			{
				bool okA = Verify(aCiphers, _length, aSalt, aTag, out _);
				bool okB = Verify(bCiphers, _length, bSalt, bTag, out _);
				if (!okA && !okB)
				{
					Vault.ThrowTampered();
				}
				if (!okA || !okB)
				{
					TamperingNotifier.Raise();
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void VerifyInlineOrThrow(
			ReadOnlySpan<ulong> a,
			ulong aSalt,
			uint aTag,
			ReadOnlySpan<ulong> b,
			ulong bSalt,
			uint bTag
		)
		{
			if (_length != 0)
			{
				bool okA = VerifyInline(_length, a, aSalt, aTag, out _);
				bool okB = VerifyInline(_length, b, bSalt, bTag, out _);
				if (!okA && !okB)
				{
					Vault.ThrowTampered();
				}
				if (!okA || !okB)
				{
					TamperingNotifier.Raise();
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private uint[] PackHalves(
			ReadOnlySpan<ulong> aCiphers,
			ulong aSalt,
			ReadOnlySpan<ulong> bCiphers,
			ulong bSalt
		)
		{
			// Each half carries its own storage key ([salt, ciphers, tag, key]),
			// mirroring the single-copy layout twice.
			KeySet saveKeyA = Vault.NewStorageKey();
			uint[] packedA = PackCopy(aSalt, aCiphers, saveKeyA);
			KeySet saveKeyB = Vault.NewStorageKey();
			uint[] packedB = PackCopy(bSalt, bCiphers, saveKeyB);
			uint[] packed = new uint[packedA.Length + packedB.Length + 1];
			packed[0] = (uint)_length;
			Array.Copy(packedA, 0, packed, 1, packedA.Length);
			Array.Copy(packedB, 0, packed, 1 + packedA.Length, packedB.Length);
			return packed;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint[] PackCopy(ulong salt, ReadOnlySpan<ulong> ciphers, in KeySet saveKey)
		{
			ulong[] words = new ulong[ciphers.Length + 2 + KeySet.WordCount];
			words[0] = salt;
			KeySet rkP = Vault.DeriveProcessKeys(salt);
			KeySet rkS = Keys.Derive(salt, saveKey);
			for (int i = 0; i < ciphers.Length; i++)
			{
				words[1 + i] = Vault.SealWord(Vault.OpenWord(ciphers[i], rkP), rkS);
			}
			words[ciphers.Length + 1] = 0UL;
			saveKey.CopyTo(words.AsSpan(ciphers.Length + 2));
			// The tag covers the ciphers AND the key words (the tag slot itself
			// reads as zero while hashing); short Mac inputs mix rk.K3 only, so a
			// cipher-only tag would leave key-word flips silent.
			words[ciphers.Length + 1] = Vault.ComputeTag(
				words.AsSpan(1, ciphers.Length + 1 + KeySet.WordCount),
				rkS
			);
			return SerializationFormat.Pack(words);
		}

		void ISecureSerialization.LoadFromSerialized(uint[]? packed) => LoadFromSerialized(packed);

		private void LoadFromSerialized(uint[]? packed)
		{
			// Dual halves, each [salt, ciphers, tag, key] + the length prefix.
			// Minimum: 1 + 2 * (2 * (0 + 2 + KeySet.WordCount)) = 25 uints.
			if (packed == null || packed.Length < 25 || (packed.Length - 1) % 4 != 0)
			{
				this = default;
				return;
			}
			_length = (int)packed[0];
			int halfUints = (packed.Length - 1) / 2;
			int cipherCount = halfUints / 2 - 2 - KeySet.WordCount;
			// Length/word-count coherence: a lying length prefix is tampered data.
			if (_length < 0 || cipherCount != (_length + 3) / 4)
			{
				Vault.ThrowTampered();
			}
			bool okA = TryParseHalf(
				packed,
				1,
				cipherCount,
				_length,
				out ulong saltA,
				out ulong[] cA,
				out uint tagA
			);
			bool okB = TryParseHalf(
				packed,
				1 + halfUints,
				cipherCount,
				_length,
				out ulong saltB,
				out ulong[] cB,
				out uint tagB
			);
			if (cipherCount == 0)
			{
				// No words: both salts zero = never-assigned default (stays null);
				// both nonzero = stored "" (materialized empty); mixed = tampered.
				if (saltA == 0UL && saltB == 0UL)
				{
					_salt = 0UL;
					_ciphers = null!;
					_tag = 0U;
					_saltB = 0UL;
					_ciphersB = null!;
					_tagB = 0U;
					_mode = StorageMode.Unassigned;
					return;
				}
				if (saltA != 0UL && saltB != 0UL)
				{
					_salt = saltA;
					_ciphers = Array.Empty<ulong>();
					_tag = Vault.ComputeTag(_ciphers, Vault.DeriveProcessKeys(_salt));
					_saltB = saltB;
					_ciphersB = Array.Empty<ulong>();
					_tagB = Vault.ComputeTag(_ciphersB, Vault.DeriveProcessKeys(_saltB));
					_mode = StorageMode.Inline;
					return;
				}
				Vault.ThrowTampered();
			}
			if (okA && okB)
			{
				PlaceHalf(saltA, cA, tagA, backup: false);
				PlaceHalf(saltB, cB, tagB, backup: true);
				return;
			}
			if (okA)
			{
				PlaceHalf(saltA, cA, tagA, backup: false);
				_saltB = Vault.RandomSalt();
				SealBackupStore(Decode(saltA, cA, Vault.DeriveProcessKeys(saltA)), backup: true);
				TamperingNotifier.Raise();
				return;
			}
			if (okB)
			{
				PlaceHalf(saltB, cB, tagB, backup: true);
				_salt = Vault.RandomSalt();
				SealBackupStore(Decode(saltB, cB, Vault.DeriveProcessKeys(saltB)), backup: false);
				TamperingNotifier.Raise();
				return;
			}
			Vault.ThrowTampered();
		}

		/// <summary>Places one restored half into the mode-appropriate store (inline at or under capacity).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void PlaceHalf(ulong salt, ulong[] ciphers, uint tag, bool backup)
		{
			if (_length <= InlineCapacity)
			{
				// Re-tag under the length-bound inline tag (loaded tags are legacy).
				KeySet rk = Vault.DeriveProcessKeys(salt);
				Span<ulong> words = stackalloc ulong[InlineCapacity / 4];
				ciphers.AsSpan().CopyTo(words);
				uint inlineTag = InlineTag(_length, words, rk);
				if (backup)
				{
					_saltB = salt;
					_w0B = words[0];
					_w1B = words[1];
					_w2B = words[2];
					_w3B = words[3];
					_tagB = inlineTag;
					_ciphersB = null!;
				}
				else
				{
					_salt = salt;
					_w0 = words[0];
					_w1 = words[1];
					_w2 = words[2];
					_w3 = words[3];
					_tag = inlineTag;
					_ciphers = null!;
				}
				_mode = StorageMode.Inline;
				return;
			}
			if (backup)
			{
				_saltB = salt;
				_ciphersB = ciphers;
				_tagB = tag;
			}
			else
			{
				_salt = salt;
				_ciphers = ciphers;
				_tag = tag;
			}
			_mode = StorageMode.Heap;
		}

		/// <summary>Reseals plaintext into one backup store (mode-appropriate) during heal.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SealBackupStore(string plain, bool backup)
		{
			if (_length <= InlineCapacity)
			{
				SealInlineCopies(plain.AsSpan(), sealA: !backup, sealB: backup);
				if (backup)
				{
					_ciphersB = null!;
					return;
				}
				_ciphers = null!;
				return;
			}
			if (backup)
			{
				(_ciphersB, _tagB) = SealWords(plain.AsSpan(), _length, _saltB);
				return;
			}
			(_ciphers, _tag) = SealWords(plain.AsSpan(), _length, _salt);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TryParseHalf(
			uint[] packed,
			int offset,
			int cipherCount,
			int length,
			out ulong salt,
			out ulong[] ciphers,
			out uint tag
		)
		{
			int wordCount = cipherCount + 2 + KeySet.WordCount;
			ulong[] words = new ulong[wordCount];
			for (int i = 0; i < wordCount; i++)
			{
				words[i] =
					(uint)packed[offset + i * 2] | (ulong)(uint)packed[offset + 1 + i * 2] << 32;
			}
			salt = words[0];
			KeySet rkS = Keys.Derive(salt, KeySet.FromWords(words.AsSpan(cipherCount + 2)));
			uint storedTag = (uint)words[cipherCount + 1];
			words[cipherCount + 1] = 0UL;
			if (
				Vault.ComputeTag(words.AsSpan(1, cipherCount + 1 + KeySet.WordCount), rkS)
				!= storedTag
			)
			{
				ciphers = null!;
				tag = 0U;
				return false;
			}
			KeySet rkP = Vault.DeriveProcessKeys(salt);
			ciphers = cipherCount == 0 ? Array.Empty<ulong>() : new ulong[cipherCount];
			for (int i = 0; i < cipherCount; i++)
			{
				ciphers[i] = Vault.SealWord(Vault.OpenWord(words[1 + i], rkS), rkP);
			}
			tag = HeapTag(length, ciphers, rkP);
			return true;
		}

#if UNITY_5_3_OR_NEWER
		[UnityEngine.SerializeField, UnityEngine.HideInInspector]
		private uint[]? _serialized;

		void UnityEngine.ISerializationCallbackReceiver.OnBeforeSerialize()
		{
			_serialized = ((ISecureSerialization)this).SaveToSerialized();
		}

		void UnityEngine.ISerializationCallbackReceiver.OnAfterDeserialize()
		{
			// Restores through a direct instance call: casting this to
			// ISecureSerialization would box the struct and the restored
			// state would be lost with the box.
			LoadFromSerialized(_serialized);
		}
#endif

		/// <summary>Secures a string value. Never accepts null (throws <see cref="ArgumentNullException"/>).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureString(string value)
		{
			if (value is null)
			{
				throw new ArgumentNullException(nameof(value));
			}
#if UNITY_5_3_OR_NEWER
			_serialized = default;
#endif
			_salt = 0UL;
			_ciphers = null!;
			_tag = 0U;
			_saltB = 0UL;
			_ciphersB = null!;
			_tagB = 0U;
			_length = 0;
			_mode = StorageMode.Unassigned;
			_w0 = 0UL;
			_w1 = 0UL;
			_w2 = 0UL;
			_w3 = 0UL;
			_w0B = 0UL;
			_w1B = 0UL;
			_w2B = 0UL;
			_w3B = 0UL;
			SealAll(value.AsSpan());
		}

		/// <summary>Seals characters into the mode-appropriate store (inline at or under capacity).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SealAll(ReadOnlySpan<char> value)
		{
			_length = value.Length;
			_salt = Vault.RandomSalt();
			_saltB = Vault.RandomSalt();
			if (value.Length <= InlineCapacity)
			{
				_mode = StorageMode.Inline;
				SealInlineCopies(value, sealA: true, sealB: true);
				_ciphers = null!;
				_ciphersB = null!;
				return;
			}
			_mode = StorageMode.Heap;
			(_ciphers, _tag) = SealWords(value, _length, _salt);
			(_ciphersB, _tagB) = SealWords(value, _length, _saltB);
		}

		/// <summary>Seals characters into inline copies (uses the current salts).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SealInlineCopies(ReadOnlySpan<char> value, bool sealA, bool sealB)
		{
			Span<ulong> words = stackalloc ulong[InlineCapacity / 4];
			if (sealA)
			{
				KeySet rk = Vault.DeriveProcessKeys(_salt);
				SealInto(value, _length, _salt, rk, words);
				words.Slice((_length + 3) / 4).Clear();
				_w0 = words[0];
				_w1 = words[1];
				_w2 = words[2];
				_w3 = words[3];
				_tag = InlineTag(_length, words, rk);
			}
			if (sealB)
			{
				KeySet rkB = Vault.DeriveProcessKeys(_saltB);
				SealInto(value, _length, _saltB, rkB, words);
				words.Slice((_length + 3) / 4).Clear();
				_w0B = words[0];
				_w1B = words[1];
				_w2B = words[2];
				_w3B = words[3];
				_tagB = InlineTag(_length, words, rkB);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void SealInto(
			ReadOnlySpan<char> value,
			int length,
			ulong salt,
			in KeySet rk,
			Span<ulong> ciphers
		)
		{
			int cellCount = (length + 3) / 4;
			for (int i = 0; i < cellCount; i++)
			{
				int offset = i * 4;
				int chars = Math.Min(4, length - offset);
				ulong word = 0UL;
				for (int j = 0; j < chars; j++)
				{
					word |= (ulong)value[offset + j] << (j * 16);
				}
				ciphers[i] = Vault.SealWord(word ^ Vault.MixStream(salt, (ulong)i), rk);
			}
		}

		/// <summary>Inline tag covers the length plus the live words.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint InlineTag(int length, ReadOnlySpan<ulong> words, in KeySet rk)
		{
			Span<ulong> tagged = stackalloc ulong[(InlineCapacity / 4) + 1];
			tagged[0] = (ulong)length;
			int cells = (length + 3) / 4;
			words.Slice(0, cells).CopyTo(tagged.Slice(1));
			return Vault.ComputeTag(tagged.Slice(0, cells + 1), rk);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool VerifyInline(
			int length,
			ReadOnlySpan<ulong> words,
			ulong salt,
			uint tag,
			out KeySet rk
		)
		{
			rk = Vault.DeriveProcessKeys(salt);
			return InlineTag(length, words, rk) == tag;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void CopyInlineWords(Span<ulong> destination, bool backup)
		{
			if (backup)
			{
				destination[0] = _w0B;
				destination[1] = _w1B;
				destination[2] = _w2B;
				destination[3] = _w3B;
				return;
			}
			destination[0] = _w0;
			destination[1] = _w1;
			destination[2] = _w2;
			destination[3] = _w3;
		}

		/// <summary>
		/// Re-seals one inline copy from recovered characters with a fresh salt,
		/// healing a singly-tampered span read. The surviving copy is untouched.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void ResealInlineBackup(ReadOnlySpan<char> plain, bool backup)
		{
			Span<ulong> words = stackalloc ulong[InlineCapacity / 4];
			ulong salt = Vault.RandomSalt();
			KeySet rk = Vault.DeriveProcessKeys(salt);
			SealInto(plain, _length, salt, rk, words);
			words.Slice((_length + 3) / 4).Clear();
			uint tag = InlineTag(_length, words, rk);
			if (backup)
			{
				_saltB = salt;
				_w0B = words[0];
				_w1B = words[1];
				_w2B = words[2];
				_w3B = words[3];
				_tagB = tag;
				_ciphersB = null!;
			}
			else
			{
				_salt = salt;
				_w0 = words[0];
				_w1 = words[1];
				_w2 = words[2];
				_w3 = words[3];
				_tag = tag;
				_ciphers = null!;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static (ulong[] ciphers, uint tag) SealWords(
			ReadOnlySpan<char> value,
			int length,
			ulong salt
		)
		{
			KeySet rk = Vault.DeriveProcessKeys(salt);
			if (length == 0)
			{
				// Explicit "": genuine empty state (salted tag over zero words),
				// distinct from a never-assigned default. Array.Empty allocates nothing.
				ulong[] empty = Array.Empty<ulong>();
				return (empty, Vault.ComputeTag(empty, rk));
			}
			int cellCount = (length + 3) / 4;
			ulong[] ciphers = new ulong[cellCount];
			SealInto(value, length, salt, rk, ciphers);
			return (ciphers, HeapTag(length, ciphers, rk));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint HeapTag(int length, ReadOnlySpan<ulong> ciphers, in KeySet rk) =>
			Vault.ComputeTag(unchecked((ulong)(uint)length), ciphers, rk);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool Verify(
			ReadOnlySpan<ulong> ciphers,
			int length,
			ulong salt,
			uint tag,
			out KeySet rk
		)
		{
			// The derived keys are handed to the winning decode, so a read pays
			// one derivation per copy instead of two.
			rk = Vault.DeriveProcessKeys(salt);
			return HeapTag(length, ciphers, rk) == tag;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void DecodeWords(
			in KeySet rk,
			ulong salt,
			ReadOnlySpan<ulong> ciphers,
			int length,
			Span<char> destination
		)
		{
			for (int i = 0; i < ciphers.Length; i++)
			{
				ulong word = Vault.OpenWord(ciphers[i], rk) ^ Vault.MixStream(salt, (ulong)i);
				int offset = i * 4;
				int chars = Math.Min(4, length - offset);
				for (int j = 0; j < chars; j++)
				{
					destination[offset + j] = (char)(word >> (j * 16));
				}
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private string Decode(ulong salt, ulong[] ciphers, in KeySet rk)
		{
			return string.Create(
				_length,
				(rk, salt, ciphers, _length),
				static (span, s) => DecodeWords(s.rk, s.salt, s.ciphers, s._length, span)
			);
		}

		/// <summary>Gets the decrypted plain value. Empty when never assigned; never null.</summary>
		public string Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				if (_mode == StorageMode.Unassigned)
				{
					return string.Empty;
				}
				if (!StoreIsCoherent())
				{
					Vault.ThrowTampered();
				}
				if (_length == 0)
				{
					return string.Empty;
				}
				if (_mode == StorageMode.Inline)
				{
					return DecryptedInline();
				}
				bool okA = Verify(_ciphers!, _length, _salt, _tag, out KeySet rkA);
				bool okB = Verify(_ciphersB!, _length, _saltB, _tagB, out KeySet rkB);
				if (okA && okB)
				{
					return Decode(_salt, _ciphers!, rkA);
				}
				if (okA || okB)
				{
					string recovered = okA
						? Decode(_salt, _ciphers!, rkA)
						: Decode(_saltB, _ciphersB!, rkB);
					// Heal the damaged copy from the recovered plaintext (fresh
					// salt), mirroring the load path — heal before raising so a
					// handler re-reading sees a healthy value.
					if (okA)
					{
						_saltB = Vault.RandomSalt();
						SealBackupStore(recovered, backup: true);
					}
					else
					{
						_salt = Vault.RandomSalt();
						SealBackupStore(recovered, backup: false);
					}
					TamperingNotifier.Raise();
					return recovered;
				}
				Vault.ThrowTampered();
				return string.Empty;
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private string DecryptedInline()
		{
			Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> b = stackalloc ulong[InlineCapacity / 4];
			CopyInlineWords(a, backup: false);
			CopyInlineWords(b, backup: true);
			bool okA = VerifyInline(_length, a, _salt, _tag, out KeySet rkA);
			bool okB = VerifyInline(_length, b, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				return DecodeInlineString(_salt, a, rkA);
			}
			if (okA || okB)
			{
				string recovered = okA
					? DecodeInlineString(_salt, a, rkA)
					: DecodeInlineString(_saltB, b, rkB);
				if (okA)
				{
					_saltB = Vault.RandomSalt();
					SealBackupStore(recovered, backup: true);
				}
				else
				{
					_salt = Vault.RandomSalt();
					SealBackupStore(recovered, backup: false);
				}
				TamperingNotifier.Raise();
				return recovered;
			}
			Vault.ThrowTampered();
			return string.Empty;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private string DecodeInlineString(ulong salt, ReadOnlySpan<ulong> words, in KeySet rk)
		{
			Span<char> plain = stackalloc char[InlineCapacity];
			DecodeWords(rk, salt, words, _length, plain);
			return new string(plain.Slice(0, _length));
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>. The output is never null (empty on failure).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out string value)
		{
			if (_mode == StorageMode.Unassigned)
			{
				value = string.Empty;
				return false;
			}
			if (!StoreIsCoherent())
			{
				TamperingNotifier.Raise();
				value = string.Empty;
				return false;
			}
			if (_length == 0)
			{
				value = string.Empty;
				return true;
			}
			if (_mode == StorageMode.Inline)
			{
				return TryDecryptInline(out value);
			}
			bool okA = Verify(_ciphers!, _length, _salt, _tag, out KeySet rkA);
			bool okB = Verify(_ciphersB!, _length, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				value = Decode(_salt, _ciphers!, rkA);
				return true;
			}
			if (okA || okB)
			{
				value = okA ? Decode(_salt, _ciphers!, rkA) : Decode(_saltB, _ciphersB!, rkB);
				if (okA)
				{
					_saltB = Vault.RandomSalt();
					SealBackupStore(value, backup: true);
				}
				else
				{
					_salt = Vault.RandomSalt();
					SealBackupStore(value, backup: false);
				}
				TamperingNotifier.Raise();
				return true;
			}
			TamperingNotifier.Raise();
			value = string.Empty;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool TryDecryptInline(out string value)
		{
			Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> b = stackalloc ulong[InlineCapacity / 4];
			CopyInlineWords(a, backup: false);
			CopyInlineWords(b, backup: true);
			bool okA = VerifyInline(_length, a, _salt, _tag, out KeySet rkA);
			bool okB = VerifyInline(_length, b, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				value = DecodeInlineString(_salt, a, rkA);
				return true;
			}
			if (okA || okB)
			{
				value = okA
					? DecodeInlineString(_salt, a, rkA)
					: DecodeInlineString(_saltB, b, rkB);
				if (okA)
				{
					_saltB = Vault.RandomSalt();
					SealBackupStore(value, backup: true);
				}
				else
				{
					_salt = Vault.RandomSalt();
					SealBackupStore(value, backup: false);
				}
				TamperingNotifier.Raise();
				return true;
			}
			TamperingNotifier.Raise();
			value = string.Empty;
			return false;
		}

		/// <summary>Copies the decrypted characters into the destination span without allocating. The destination must hold at least <see cref="Length"/> characters. No-op when never assigned; throws when tampered, with the same semantics as <see cref="Decrypted"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void CopyTo(Span<char> destination)
		{
			if (_mode == StorageMode.Unassigned)
			{
				return;
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			if (destination.Length < _length)
			{
				throw new ArgumentException("Destination too short.", nameof(destination));
			}
			if (_length == 0)
			{
				return;
			}
			if (_mode == StorageMode.Inline)
			{
				CopyToInline(destination);
				return;
			}
			bool okA = Verify(_ciphers!, _length, _salt, _tag, out KeySet rkA);
			bool okB = Verify(_ciphersB!, _length, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				DecodeInto(rkA, _salt, _ciphers!, destination);
				return;
			}
			if (okA || okB)
			{
				if (okA)
				{
					DecodeInto(rkA, _salt, _ciphers!, destination);
				}
				else
				{
					DecodeInto(rkB, _saltB, _ciphersB!, destination);
				}
				// Heal the damaged array from the just-decoded destination span.
				ReadOnlySpan<char> plain = destination.Slice(0, _length);
				if (okA)
				{
					_saltB = Vault.RandomSalt();
					(_ciphersB, _tagB) = SealWords(plain, _length, _saltB);
				}
				else
				{
					_salt = Vault.RandomSalt();
					(_ciphers, _tag) = SealWords(plain, _length, _salt);
				}
				TamperingNotifier.Raise();
				return;
			}
			Vault.ThrowTampered();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void CopyToInline(Span<char> destination)
		{
			Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> b = stackalloc ulong[InlineCapacity / 4];
			CopyInlineWords(a, backup: false);
			CopyInlineWords(b, backup: true);
			bool okA = VerifyInline(_length, a, _salt, _tag, out KeySet rkA);
			bool okB = VerifyInline(_length, b, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				DecodeInto(rkA, _salt, a, destination);
				return;
			}
			if (okA || okB)
			{
				if (okA)
				{
					DecodeInto(rkA, _salt, a, destination);
				}
				else
				{
					DecodeInto(rkB, _saltB, b, destination);
				}
				ResealInlineBackup(destination.Slice(0, _length), backup: okA);
				TamperingNotifier.Raise();
				return;
			}
			Vault.ThrowTampered();
		}

		/// <summary>
		/// Tries to copy the decrypted characters into the destination span without
		/// allocating and without throwing. Returns false (writing nothing) when never
		/// assigned, doubly tampered, or the destination is too short; tampering still
		/// raises <see cref="TamperingNotifier.TamperingDetected"/>. A singly-tampered
		/// value recovers, heals, and returns true like <see cref="CopyTo"/>.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryCopyTo(Span<char> destination, out int charsWritten)
		{
			if (_mode == StorageMode.Unassigned)
			{
				charsWritten = 0;
				return false;
			}
			if (!StoreIsCoherent())
			{
				TamperingNotifier.Raise();
				charsWritten = 0;
				return false;
			}
			if (destination.Length < _length)
			{
				charsWritten = 0;
				return false;
			}
			if (_length == 0)
			{
				charsWritten = 0;
				return true;
			}
			return _mode == StorageMode.Inline
				? TryCopyToInline(destination, out charsWritten)
				: TryCopyToHeap(destination, out charsWritten);
		}

		private bool TryCopyToHeap(Span<char> destination, out int charsWritten)
		{
			bool okA = Verify(_ciphers!, _length, _salt, _tag, out KeySet rkA);
			bool okB = Verify(_ciphersB!, _length, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				DecodeInto(rkA, _salt, _ciphers!, destination);
				charsWritten = _length;
				return true;
			}
			if (okA || okB)
			{
				if (okA)
				{
					DecodeInto(rkA, _salt, _ciphers!, destination);
				}
				else
				{
					DecodeInto(rkB, _saltB, _ciphersB!, destination);
				}
				ReadOnlySpan<char> plain = destination.Slice(0, _length);
				if (okA)
				{
					_saltB = Vault.RandomSalt();
					(_ciphersB, _tagB) = SealWords(plain, _length, _saltB);
				}
				else
				{
					_salt = Vault.RandomSalt();
					(_ciphers, _tag) = SealWords(plain, _length, _salt);
				}
				TamperingNotifier.Raise();
				charsWritten = _length;
				return true;
			}
			TamperingNotifier.Raise();
			charsWritten = 0;
			return false;
		}

		private bool TryCopyToInline(Span<char> destination, out int charsWritten)
		{
			Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> b = stackalloc ulong[InlineCapacity / 4];
			CopyInlineWords(a, backup: false);
			CopyInlineWords(b, backup: true);
			bool okA = VerifyInline(_length, a, _salt, _tag, out KeySet rkA);
			bool okB = VerifyInline(_length, b, _saltB, _tagB, out KeySet rkB);
			if (okA && okB)
			{
				DecodeInto(rkA, _salt, a, destination);
				charsWritten = _length;
				return true;
			}
			if (okA || okB)
			{
				if (okA)
				{
					DecodeInto(rkA, _salt, a, destination);
				}
				else
				{
					DecodeInto(rkB, _saltB, b, destination);
				}
				ResealInlineBackup(destination.Slice(0, _length), backup: okA);
				TamperingNotifier.Raise();
				charsWritten = _length;
				return true;
			}
			TamperingNotifier.Raise();
			charsWritten = 0;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void DecodeInto(
			in KeySet rk,
			ulong salt,
			ReadOnlySpan<ulong> ciphers,
			Span<char> destination
		)
		{
			DecodeWords(rk, salt, ciphers, _length, destination);
		}

		/// <summary>Parses a string into its secured form. Never accepts null (throws <see cref="ArgumentNullException"/>).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureString Parse(string value, IFormatProvider? provider) =>
			new SecureString(value);

		/// <summary>Tries to parse a string into its secured form. Returns false on null (result is default).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryParse(
			string? value,
			IFormatProvider? provider,
			out SecureString result
		)
		{
			if (value is null)
			{
				result = default;
				return false;
			}
			result = new SecureString(value);
			return true;
		}

		/// <summary>Parses a character span into its secured form, sealing straight from the span.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureString Parse(ReadOnlySpan<char> value, IFormatProvider? provider) =>
			SealSpan(value);

		/// <summary>Tries to parse a character span into its secured form, sealing straight from the span (never fails).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryParse(
			ReadOnlySpan<char> value,
			IFormatProvider? provider,
			out SecureString result
		)
		{
			result = SealSpan(value);
			return true;
		}

		/// <summary>Constructs a wrapper sealing directly from characters (no intermediate string).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static SecureString SealSpan(ReadOnlySpan<char> value)
		{
			SecureString result = default;
			result.SealAll(value);
			return result;
		}

#if NET7_0_OR_GREATER
		/// <summary>Parses a string into its secured form (explicit parsing).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static SecureString System.IParsable<SecureString>.Parse(
			string s,
			IFormatProvider? provider
		) => Parse(s, provider);

		/// <summary>Tries to parse a string into its secured form (explicit parsing).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static bool System.IParsable<SecureString>.TryParse(
			string? s,
			IFormatProvider? provider,
			out SecureString result
		) => TryParse(s, provider, out result);

		/// <summary>Parses a character span into its secured form (explicit parsing).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static SecureString System.ISpanParsable<SecureString>.Parse(
			ReadOnlySpan<char> s,
			IFormatProvider? provider
		) => Parse(s, provider);

		/// <summary>Tries to parse a character span into its secured form (explicit parsing).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		static bool System.ISpanParsable<SecureString>.TryParse(
			ReadOnlySpan<char> s,
			IFormatProvider? provider,
			out SecureString result
		) => TryParse(s, provider, out result);
#endif

		/// <summary>Compares this value with another secured string for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureString other)
		{
			return string.Equals(Decrypted, other.Decrypted, StringComparison.Ordinal);
		}

		/// <summary>
		/// Compares the decrypted value with the given characters using a bounded stack
		/// buffer or a rented buffer for larger values. Empty when never assigned
		/// (compares empty against input); throws when tampered, with the same semantics
		/// as <see cref="Decrypted"/>.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool SequenceEqual(ReadOnlySpan<char> value)
		{
			if (_mode == StorageMode.Unassigned)
			{
				return value.IsEmpty;
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			if (
				_mode == StorageMode.Heap
				&& _ciphers.Length != WordCountForLength(_length)
				&& _ciphersB.Length != WordCountForLength(_length)
			)
			{
				Vault.ThrowTampered();
			}
			char[]? rented = null;
			Span<char> plain =
				_length <= 256
					? stackalloc char[_length]
					: (rented = ArrayPool<char>.Shared.Rent(_length)).AsSpan(0, _length);
			try
			{
				CopyTo(plain);
				return plain.SequenceEqual(value);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(plain));
				if (rented != null)
				{
					ArrayPool<char>.Shared.Return(rented);
				}
			}
		}

		/// <summary>
		/// Decrypts onto the stack and invokes the action with the decrypted characters.
		/// The buffer is stack-allocated, sized from <see cref="Length"/>, and zeroed
		/// before this method returns — even when the action throws. Invokes the action
		/// with empty when never assigned; throws <see cref="TamperedException"/> when
		/// both copies are tampered; a singly-tampered value recovers, heals, and raises
		/// <see cref="TamperingNotifier.TamperingDetected"/> before the action runs.
		/// Very long strings stack-allocate the full length: prefer
		/// <see cref="CopyTo(Span{char})"/> with a pooled buffer for huge values.
		/// The span must not be stored, captured, or used after the action returns.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void StackDecrypt(DecryptedSpanAction action)
		{
			if (action is null)
			{
				throw new ArgumentNullException(nameof(action));
			}
			if (_mode == StorageMode.Unassigned)
			{
				Span<char> empty = Span<char>.Empty;
				try
				{
					action(empty);
				}
				finally
				{
					CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(empty));
				}
				return;
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			Span<char> buffer = stackalloc char[_length];
			try
			{
				CopyTo(buffer);
				action(buffer);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Decrypts onto the stack and returns the function result. Throwing counterpart
		/// of <see cref="TryStackDecrypt{TResult}(DecryptedSpanFunc{TResult}, out TResult)"/>:
		/// tamper failures throw and never assigned invokes with empty (see <see cref="StackDecrypt(DecryptedSpanAction)"/>).
		/// The buffer is zeroed before this method returns — even when the function throws.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public TResult StackDecrypt<TResult>(DecryptedSpanFunc<TResult> func)
		{
			if (func is null)
			{
				throw new ArgumentNullException(nameof(func));
			}
			if (_mode == StorageMode.Unassigned)
			{
				Span<char> empty = Span<char>.Empty;
				try
				{
					return func(empty);
				}
				finally
				{
					CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(empty));
				}
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			Span<char> buffer = stackalloc char[_length];
			try
			{
				CopyTo(buffer);
				return func(buffer);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Stateful decrypts onto the stack and returns the function result. Use a
		/// <c>static</c> lambda with explicit <paramref name="state"/> to stay
		/// allocation-free (a capturing lambda allocates a closure). Same
		/// semantics as <see cref="StackDecrypt(DecryptedSpanAction)"/> (empty when never assigned).
		/// The buffer is zeroed before this method returns — even when the function throws.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public TResult StackDecrypt<TState, TResult>(
			TState state,
			DecryptedSpanFunc<TState, TResult> func
		)
		{
			if (func is null)
			{
				throw new ArgumentNullException(nameof(func));
			}
			if (_mode == StorageMode.Unassigned)
			{
				Span<char> empty = Span<char>.Empty;
				try
				{
					return func(empty, state);
				}
				finally
				{
					CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(empty));
				}
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			Span<char> buffer = stackalloc char[_length];
			try
			{
				CopyTo(buffer);
				return func(buffer, state);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Stateful decrypts onto the stack and invokes the action with the decrypted
		/// characters. Use a <c>static</c> lambda with explicit <paramref name="state"/>
		/// to stay allocation-free (a capturing lambda allocates a closure). Same
		/// semantics as <see cref="StackDecrypt(DecryptedSpanAction)"/> (empty when never assigned).
		/// The buffer is zeroed before this method returns — even when the action throws.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void StackDecrypt<TState>(TState state, DecryptedSpanAction<TState> action)
		{
			if (action is null)
			{
				throw new ArgumentNullException(nameof(action));
			}
			if (_mode == StorageMode.Unassigned)
			{
				Span<char> empty = Span<char>.Empty;
				try
				{
					action(empty, state);
				}
				finally
				{
					CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(empty));
				}
				return;
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			Span<char> buffer = stackalloc char[_length];
			try
			{
				CopyTo(buffer);
				action(buffer, state);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Decrypts onto the stack and invokes the action without ever throwing for
		/// tamper/corruption: returns <c>false</c> (writing nothing observable) when
		/// never assigned or doubly tampered, <c>true</c> otherwise. A singly-tampered
		/// value recovers, heals, and returns <c>true</c> (tampering still raises
		/// <see cref="TamperingNotifier.TamperingDetected"/>). The buffer is zeroed
		/// before this method returns — even when the action throws. Exceptions thrown
		/// by the action itself still propagate.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryStackDecrypt(DecryptedSpanAction action)
		{
			if (action is null)
			{
				throw new ArgumentNullException(nameof(action));
			}
			if (_mode == StorageMode.Unassigned)
			{
				return false;
			}
			if (!CanStackDecrypt())
			{
				TamperingNotifier.Raise();
				return false;
			}
			Span<char> buffer = stackalloc char[_length];
			if (!TryCopyTo(buffer, out _))
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
				return false;
			}
			try
			{
				action(buffer);
				return true;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Decrypts onto the stack and returns the function result via
		/// <paramref name="result"/>. Returns <c>false</c> (with
		/// <paramref name="result"/> set to its default) when never assigned or
		/// doubly tampered — no exception-unwinding cost on the tampered path. A
		/// singly-tampered value recovers, heals, and returns <c>true</c> (tampering
		/// still raises <see cref="TamperingNotifier.TamperingDetected"/>). The buffer
		/// is zeroed before this method returns — even when the function throws.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryStackDecrypt<TResult>(DecryptedSpanFunc<TResult> func, out TResult result)
		{
			if (func is null)
			{
				throw new ArgumentNullException(nameof(func));
			}
			if (_mode == StorageMode.Unassigned)
			{
				result = default!;
				return false;
			}
			if (!CanStackDecrypt())
			{
				TamperingNotifier.Raise();
				result = default!;
				return false;
			}
			Span<char> buffer = stackalloc char[_length];
			if (!TryCopyTo(buffer, out _))
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
				result = default!;
				return false;
			}
			try
			{
				result = func(buffer);
				return true;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Stateful decrypts onto the stack and returns the function result via
		/// <paramref name="result"/>. Returns <c>false</c> when never assigned or
		/// doubly tampered (see <see cref="TryStackDecrypt{TResult}(DecryptedSpanFunc{TResult}, out TResult)"/>).
		/// Use a <c>static</c> lambda with explicit <paramref name="state"/> to stay
		/// allocation-free. The buffer is zeroed before this method returns — even
		/// when the function throws.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryStackDecrypt<TState, TResult>(
			TState state,
			DecryptedSpanFunc<TState, TResult> func,
			out TResult result
		)
		{
			if (func is null)
			{
				throw new ArgumentNullException(nameof(func));
			}
			if (_mode == StorageMode.Unassigned)
			{
				result = default!;
				return false;
			}
			if (!CanStackDecrypt())
			{
				TamperingNotifier.Raise();
				result = default!;
				return false;
			}
			Span<char> buffer = stackalloc char[_length];
			if (!TryCopyTo(buffer, out _))
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
				result = default!;
				return false;
			}
			try
			{
				result = func(buffer, state);
				return true;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>
		/// Stateful decrypts onto the stack and invokes the action without ever throwing
		/// for tamper/corruption: returns <c>false</c> when never assigned or doubly
		/// tampered, <c>true</c> otherwise (see
		/// <see cref="TryStackDecrypt(DecryptedSpanAction)"/>). Use a <c>static</c>
		/// lambda with explicit <paramref name="state"/> to stay allocation-free. The
		/// buffer is zeroed before this method returns — even when the action throws.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryStackDecrypt<TState>(TState state, DecryptedSpanAction<TState> action)
		{
			if (action is null)
			{
				throw new ArgumentNullException(nameof(action));
			}
			if (_mode == StorageMode.Unassigned)
			{
				return false;
			}
			if (!CanStackDecrypt())
			{
				TamperingNotifier.Raise();
				return false;
			}
			Span<char> buffer = stackalloc char[_length];
			if (!TryCopyTo(buffer, out _))
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
				return false;
			}
			try
			{
				action(buffer, state);
				return true;
			}
			finally
			{
				CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer));
			}
		}

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureString other && Equals(other);

		/// <summary>Compares this value with another secured string. Unset reads as empty.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(SecureString other) => Decrypted.CompareTo(other.Decrypted);

		/// <summary>Compares this value with another object.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(object? obj) =>
			obj switch
			{
				null => 1,
				SecureString other => CompareTo(other),
				_ => throw new ArgumentException("Object must be of type SecureString.", nameof(obj)),
			};

		/// <summary>Returns the hash code of the decrypted value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode()
		{
			string s = Decrypted;
			unchecked
			{
				int hash = 17;
				for (int i = 0; i < s.Length; i++)
				{
					hash = hash * 31 + s[i];
				}
				return hash;
			}
		}

		/// <summary>Returns the decrypted value as a string. Empty when never assigned; never null.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override string ToString() => Decrypted;

		/// <summary>Tests two secured string values for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator ==(SecureString left, SecureString right) => left.Equals(right);

		/// <summary>Tests two secured string values for inequality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator !=(SecureString left, SecureString right) =>
			!left.Equals(right);

		/// <summary>Converts a plain string value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureString(string value) => new SecureString(value);

		/// <summary>
		/// Secures the characters directly from the span — no intermediate string.
		/// Seals immediately (same cost as any other write); values over 16 characters
		/// allocate their heap backing store, like every other write path.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureString(ReadOnlySpan<char> value) => SealSpan(value);

		/// <summary>
		/// Secures the characters directly from the span — no intermediate string.
		/// A separate overload from the <c>ReadOnlySpan</c> conversion because
		/// operator lookup does not chain the <c>Span</c>-to-<c>ReadOnlySpan</c> step:
		/// without this, stackalloc buffers would fail to bind. Same sealing semantics.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureString(Span<char> value) => SealSpan(value);

		/// <summary>Converts back to the plain string value (decrypts on read). Empty when never assigned; never null.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator string(SecureString value) => value.Decrypted;

		/// <summary>Concatenates two secured string values. Unset reads as empty.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureString operator +(SecureString a, SecureString b) =>
			new SecureString(a.Decrypted + b.Decrypted);
	}
}
