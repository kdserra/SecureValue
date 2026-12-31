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
			get =>
				_mode == StorageMode.Unassigned
				&& _length == 0
				&& _ciphers == null
				&& _ciphersB == null
				&& (
					_salt
					| _saltB
					| _tag
					| _tagB
					| _w0
					| _w1
					| _w2
					| _w3
					| _w0B
					| _w1B
					| _w2B
					| _w3B
				) == 0;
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
				if (IsUnset)
				{
					return 0;
				}
				if (!CanStackDecrypt())
				{
					Vault.ThrowTampered();
				}
				bool okA,
					okB;
				if (_mode == StorageMode.Inline)
					VerifyInlineStores(out _, out okA, out okB);
				else
					VerifyHeap(out _, out okA, out okB);
				if (!okA && !okB)
					Vault.ThrowTampered();
				if (!okA || !okB)
					TamperingNotifier.Raise();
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
			StoreIsCoherent()
			&& (
				_mode != StorageMode.Heap
				|| _ciphers.Length == WordCountForLength(_length)
				|| _ciphersB.Length == WordCountForLength(_length)
			);

		uint[] ISecureSerialization.SaveToSerialized()
		{
			if (IsUnset)
			{
				return Array.Empty<uint>();
			}
			if (!StoreIsCoherent())
			{
				Vault.ThrowTampered();
			}
			if (_mode == StorageMode.Heap)
			{
				KeySet keysA = Vault.DeriveProcessKeys(_salt);
				KeySet keysB = Vault.DeriveProcessKeys(_saltB);
				if (!HasValidHeapShape() || !ValidPair(keysA, keysB))
				{
					_ = Decrypted;
					keysA = Vault.DeriveProcessKeys(_salt);
					keysB = Vault.DeriveProcessKeys(_saltB);
				}
				return PackHalves(_ciphers!, keysA, _ciphersB!, keysB);
			}
			Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> b = stackalloc ulong[InlineCapacity / 4];
			KeySet inlineA = Vault.DeriveProcessKeys(_salt);
			KeySet inlineB = Vault.DeriveProcessKeys(_saltB);
			InlineTags(inlineA, inlineB.K0, inlineB.K3, out uint ta, out uint tb);
			if (ta != _tag || tb != _tagB)
			{
				_ = DecryptedInline();
				inlineA = Vault.DeriveProcessKeys(_salt);
				inlineB = Vault.DeriveProcessKeys(_saltB);
			}
			CopyInlineWords(a, backup: false);
			CopyInlineWords(b, backup: true);
			int cells = (_length + 3) / 4;
			return PackHalves(a.Slice(0, cells), inlineA, b.Slice(0, cells), inlineB);
		}

		private uint[] PackHalves(
			ReadOnlySpan<ulong> a,
			in KeySet keysA,
			ReadOnlySpan<ulong> b,
			in KeySet keysB
		)
		{
			int offset = 1 + SerializationFormat.PackedCopyLength(a.Length);
			uint[] packed = new uint[
				checked(offset + SerializationFormat.PackedCopyLength(b.Length))
			];
			packed[0] = (uint)_length;
			SerializationFormat.PackCopy(packed.AsSpan(1, offset - 1), _salt, a, keysA, _length);
			SerializationFormat.PackCopy(packed.AsSpan(offset), _saltB, b, keysB, _length);
			return packed;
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
			int length = (int)packed[0];
			int halfUints = (packed.Length - 1) / 2;
			int cipherCount = halfUints / 2 - 2 - KeySet.WordCount;
			// Length/word-count coherence: a lying length prefix is tampered data.
			if (length < 0 || cipherCount != WordCountForLength(length))
			{
				Vault.ThrowTampered();
			}

			Span<ulong> inlineA = stackalloc ulong[InlineCapacity / 4];
			Span<ulong> inlineB = stackalloc ulong[InlineCapacity / 4];
			bool inline = length <= InlineCapacity;
			ulong[]? cA = inline ? null : new ulong[cipherCount];
			ulong[]? cB = inline ? null : new ulong[cipherCount];
			Span<ulong> a = inline ? inlineA.Slice(0, cipherCount) : cA;
			Span<ulong> b = inline ? inlineB.Slice(0, cipherCount) : cB;
			bool okA = SerializationFormat.TryUnpackCopy(
				packed,
				1,
				a,
				out ulong saltA,
				out KeySet keysA,
				length
			);
			bool okB = SerializationFormat.TryUnpackCopy(
				packed,
				1 + halfUints,
				b,
				out ulong saltB,
				out KeySet keysB,
				length
			);
			if (!okA && !okB)
			{
				Vault.ThrowTampered();
			}
			if (length == 0)
			{
				// Legacy saves distinguished unset from assigned empty by the verified salt.
				if (okA && okB && (saltA == 0UL) != (saltB == 0UL))
				{
					Vault.ThrowTampered();
				}
				if ((okA ? saltA : saltB) == 0UL)
				{
					this = default;
				}
				else
				{
					_w0 = _w1 = _w2 = _w3 = _w0B = _w1B = _w2B = _w3B = 0;
					SealAll(ReadOnlySpan<char>.Empty);
				}
				if (!okA || !okB)
				{
					TamperingNotifier.Raise();
				}
				return;
			}
			if (okA && okB)
				SerializationFormat.EnsureSameValue(a, saltA, keysA, b, saltB, keysB);
			_length = length;
			if (inline)
			{
				_mode = StorageMode.Inline;
				_ciphers = _ciphersB = null!;
				if (okA)
				{
					_salt = saltA;
					_w0 = a[0];
					_w1 = cipherCount > 1 ? a[1] : 0;
					_w2 = cipherCount > 2 ? a[2] : 0;
					_w3 = cipherCount > 3 ? a[3] : 0;
					_tag = InlineTag(length, a, keysA);
				}
				if (okB)
				{
					_saltB = saltB;
					_w0B = b[0];
					_w1B = cipherCount > 1 ? b[1] : 0;
					_w2B = cipherCount > 2 ? b[2] : 0;
					_w3B = cipherCount > 3 ? b[3] : 0;
					_tagB = InlineTag(length, b, keysB);
				}
			}
			else
			{
				_mode = StorageMode.Heap;
				if (okA)
				{
					_salt = saltA;
					_ciphers = cA!;
					_tag = HeapTag(length, a, keysA);
				}
				if (okB)
				{
					_saltB = saltB;
					_ciphersB = cB!;
					_tagB = HeapTag(length, b, keysB);
				}
			}
			if (!okA || !okB)
			{
				string recovered = inline
					? DecodeInlineString(okA ? saltA : saltB, okA ? a : b, okA ? keysA : keysB)
					: (okA ? Decode(saltA, cA!, keysA) : Decode(saltB, cB!, keysB));
				RepairString(recovered, okA);
			}
		}

		/// <summary>Reseals plaintext into one backup store (mode-appropriate) during heal.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SealBackupStore(string plain, bool backup)
		{
			if (_length <= InlineCapacity)
			{
				SealInlineBackup(plain.AsSpan(), backup, backup ? _saltB : _salt);
				return;
			}
			if (backup)
			{
				(_ciphersB, _tagB) = SealWords(plain.AsSpan(), _length, _saltB);
				return;
			}
			(_ciphers, _tag) = SealWords(plain.AsSpan(), _length, _salt);
		}

#if UNITY_5_3_OR_NEWER
		[UnityEngine.SerializeField, UnityEngine.HideInInspector]
		private uint[]? _serialized;

		void UnityEngine.ISerializationCallbackReceiver.OnBeforeSerialize()
		{
			_serialized = UnitySerialization.Save(this);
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
			Vault.RandomSaltPair(out _salt, out _saltB);
			if (value.Length <= InlineCapacity)
			{
				_mode = StorageMode.Inline;
				SealInlinePair(value);
				_ciphers = null!;
				_ciphersB = null!;
				return;
			}
			_mode = StorageMode.Heap;
			int count = WordCountForLength(_length);
			_ciphers = new ulong[count];
			_ciphersB = new ulong[count];
			SealHeapPair(value, _ciphers, _ciphersB);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SealHeapPair(ReadOnlySpan<char> value, ulong[] a, ulong[] b)
		{
			KeySet keysA = Vault.DeriveProcessKeys(_salt);
			KeySet keysB = Vault.DeriveProcessKeys(_saltB);
			for (int i = 0; i < a.Length; i++)
			{
				int offset = i * 4;
				ulong word =
#if !UNITY_5_3_OR_NEWER
					BitConverter.IsLittleEndian && value.Length - offset >= 4
						? MemoryMarshal.Read<ulong>(MemoryMarshal.AsBytes(value.Slice(offset)))
						:
#endif
						ReadWord(value, offset);
				a[i] = Vault.SealWord(word ^ Vault.MixStream(_salt, (ulong)i), keysA);
				b[i] = Vault.SealWord(word ^ Vault.MixStream(_saltB, (ulong)i), keysB);
			}
			Mac.StringTags(_length, a, b, keysA, keysB.K0, keysB.K3, out _tag, out _tagB);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void SealInlineWord(
			ulong word,
			ulong index,
			in KeySet a,
			in KeySet b,
			out ulong first,
			out ulong second
		)
		{
			first = Vault.SealWord(word ^ Vault.MixStream(_salt, index), a);
			second = Vault.SealWord(word ^ Vault.MixStream(_saltB, index), b);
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
			int count = WordCountForLength(length);
			for (int i = 0; i < count; i++)
				ciphers[i] = Vault.SealWord(
					ReadWord(value, i * 4) ^ Vault.MixStream(salt, (ulong)i),
					rk
				);
		}

		// Explicit lanes work on unaligned slices and preserve UTF-16 word order on every target.
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong ReadWord(ReadOnlySpan<char> value, int offset)
		{
			if (value.Length - offset >= 4)
				return value[offset]
					| ((ulong)value[offset + 1] << 16)
					| ((ulong)value[offset + 2] << 32)
					| ((ulong)value[offset + 3] << 48);
			ulong word = value[offset];
			if (value.Length - offset >= 2)
				word |= (ulong)value[offset + 1] << 16;
			if (value.Length - offset == 3)
				word |= (ulong)value[offset + 2] << 32;
			return word;
		}

		/// <summary>Inline tag covers the length plus the live words.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint InlineTag(int length, ReadOnlySpan<ulong> words, in KeySet rk)
		{
			// Inline length occupies word zero. Heap tags number the first cipher zero instead.
			return Mac.ComputeTag(
				(ulong)length,
				words.Slice(0, (length + 3) / 4),
				rk,
				firstIndex: 1
			);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void VerifyHeap(out KeySet keys, out bool okA, out bool okB)
		{
			ulong[] a = _ciphers,
				b = _ciphersB;
			keys = Vault.DeriveProcessKeys(_salt);
			// A malformed array must not truncate the other copy's authenticated input.
			if (a.Length != b.Length)
			{
				okA = HeapTag(_length, a, keys) == _tag;
				okB = HeapTag(_length, b, Vault.DeriveProcessKeys(_saltB)) == _tagB;
				return;
			}
			Mac.StringTags(
				_length,
				a,
				b,
				keys,
				Mixing.SplitMix(_saltB ^ Keys.K0),
				Vault.DeriveProcessTagKey(_saltB),
				out uint tagA,
				out uint tagB
			);
			okA = tagA == _tag;
			okB = tagB == _tagB;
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
		private void SealInlineBackup(ReadOnlySpan<char> plain, bool backup, ulong salt)
		{
			Span<ulong> words = stackalloc ulong[InlineCapacity / 4];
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
		private bool ValidPair(in KeySet a, in KeySet b)
		{
			Mac.StringTags(
				_length,
				_ciphers,
				_ciphersB,
				a,
				b.K0,
				b.K3,
				out uint tagA,
				out uint tagB
			);
			return tagA == _tag && tagB == _tagB;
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
			int fullWords = length / 4;
			for (int i = 0; i < fullWords; i++)
			{
				ulong word = Vault.OpenWord(ciphers[i], rk) ^ Vault.MixStream(salt, (ulong)i);
				int offset = i * 4;
#if !UNITY_5_3_OR_NEWER
				if (BitConverter.IsLittleEndian)
				{
					System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(
						MemoryMarshal.AsBytes(destination.Slice(offset)),
						word
					);
					continue;
				}
#endif
				destination[offset] = (char)word;
				destination[offset + 1] = (char)(word >> 16);
				destination[offset + 2] = (char)(word >> 32);
				destination[offset + 3] = (char)(word >> 48);
			}
			int tail = length % 4;
			if (tail != 0)
			{
				ulong word =
					Vault.OpenWord(ciphers[fullWords], rk)
					^ Vault.MixStream(salt, (ulong)fullWords);
				for (int j = 0; j < tail; j++)
					destination[fullWords * 4 + j] = (char)(word >> (j * 16));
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
				if (IsUnset)
				{
					return string.Empty;
				}
				if (!StoreIsCoherent())
				{
					Vault.ThrowTampered();
				}
				if (_mode == StorageMode.Inline)
				{
					return DecryptedInline();
				}
				VerifyHeap(out KeySet rkA, out bool okA, out bool okB);
				if (okA && okB)
				{
					return Decode(_salt, _ciphers!, rkA);
				}
				if (okA || okB)
				{
					string value = Decode(
						okA ? _salt : _saltB,
						okA ? _ciphers! : _ciphersB!,
						okA ? rkA : Vault.DeriveProcessKeys(_saltB)
					);
					RepairString(value, okA);
					return value;
				}
				Vault.ThrowTampered();
				return string.Empty;
			}
		}

		private void RepairString(string value, bool primaryValid)
		{
			if (primaryValid)
				_saltB = Vault.RandomSalt();
			else
				_salt = Vault.RandomSalt();
			SealBackupStore(value, backup: primaryValid);
			TamperingNotifier.Raise();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void VerifyInlineStores(out KeySet primary, out bool okA, out bool okB)
		{
			primary = Vault.DeriveProcessKeys(_salt);
			InlineTags(
				primary,
				Mixing.SplitMix(_saltB ^ Keys.K0),
				Vault.DeriveProcessTagKey(_saltB),
				out uint first,
				out uint second
			);
			okA = first == _tag;
			okB = second == _tagB;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void WriteInlineWord(Span<char> dest, int offset, ulong word)
		{
			dest[offset] = (char)word;
			if (_length > offset + 1)
				dest[offset + 1] = (char)(word >> 16);
			if (_length > offset + 2)
				dest[offset + 2] = (char)(word >> 32);
			if (_length > offset + 3)
				dest[offset + 3] = (char)(word >> 48);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private string DecodePrimary(in KeySet keys)
		{
			Span<char> text = stackalloc char[InlineCapacity];
			DecodeInline(text, keys);
			return new string(text.Slice(0, _length));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private string DecryptedInline()
		{
			VerifyInlineStores(out KeySet rkA, out bool okA, out bool okB);
			if (okA && okB)
			{
				return DecodePrimary(rkA);
			}
			return RecoverInline(okA, okB, rkA);
		}

		private string RecoverInline(bool okA, bool okB, in KeySet rkA)
		{
			if (okA || okB)
			{
				Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
				CopyInlineWords(a, backup: !okA);
				string value = DecodeInlineString(
					okA ? _salt : _saltB,
					a,
					okA ? rkA : Vault.DeriveProcessKeys(_saltB)
				);
				RepairString(value, okA);
				return value;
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
			if (IsUnset)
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
			if (_mode == StorageMode.Inline)
			{
				return TryDecryptInline(out value);
			}
			VerifyHeap(out KeySet rkA, out bool okA, out bool okB);
			if (okA && okB)
			{
				value = Decode(_salt, _ciphers!, rkA);
				return true;
			}
			if (okA || okB)
			{
				value = Decode(
					okA ? _salt : _saltB,
					okA ? _ciphers! : _ciphersB!,
					okA ? rkA : Vault.DeriveProcessKeys(_saltB)
				);
				RepairString(value, okA);
				return true;
			}
			TamperingNotifier.Raise();
			value = string.Empty;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool TryDecryptInline(out string value)
		{
			VerifyInlineStores(out KeySet rkA, out bool okA, out bool okB);
			if (okA && okB)
			{
				value = DecodePrimary(rkA);
				return true;
			}
			if (okA || okB)
			{
				Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
				CopyInlineWords(a, backup: !okA);

				value = DecodeInlineString(
					okA ? _salt : _saltB,
					a,
					okA ? rkA : Vault.DeriveProcessKeys(_saltB)
				);
				RepairString(value, okA);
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
			if (IsUnset)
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
			bool valid =
				_mode == StorageMode.Inline
					? TryCopyToInline(destination, out _)
					: TryCopyToHeap(destination, out _);
			if (!valid)
				// TryCopyTo already raised the tamper notification.
				throw new TamperedException();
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
			if (IsUnset)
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
			return _mode == StorageMode.Inline
				? TryCopyToInline(destination, out charsWritten)
				: TryCopyToHeap(destination, out charsWritten);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool TryCopyToHeap(Span<char> destination, out int charsWritten)
		{
			VerifyHeap(out KeySet rkA, out bool okA, out bool okB);
			if (okA && okB)
			{
				DecodeInto(rkA, _salt, _ciphers!, destination);
				charsWritten = _length;
				return true;
			}
			if (okA || okB)
			{
				RecoverInto(
					destination,
					okA,
					okA ? _ciphers! : _ciphersB!,
					okA ? rkA : Vault.DeriveProcessKeys(_saltB)
				);
				charsWritten = _length;
				return true;
			}
			TamperingNotifier.Raise();
			charsWritten = 0;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool TryCopyToInline(Span<char> destination, out int charsWritten)
		{
			VerifyInlineStores(out KeySet rkA, out bool okA, out bool okB);
			if (okA && okB)
			{
				DecodeInline(destination, rkA);
				charsWritten = _length;
				return true;
			}
			if (okA || okB)
			{
				Span<ulong> a = stackalloc ulong[InlineCapacity / 4];
				CopyInlineWords(a, backup: !okA);
				RecoverInto(destination, okA, a, okA ? rkA : Vault.DeriveProcessKeys(_saltB));
				charsWritten = _length;
				return true;
			}
			TamperingNotifier.Raise();
			charsWritten = 0;
			return false;
		}

		// Neither the serialized cache nor the heap arrays are ever written here.
		internal SecureReadStatus ReadShared(
			SecureReadOperation operation,
			Span<char> destination,
			bool measure,
			out int count
		)
		{
			count = 0;
			if (IsUnset)
				return SecureReadStatus.Unset;
			if (!CanStackDecrypt())
			{
				operation.Observe();
				return SecureReadStatus.Invalid;
			}
			bool a,
				b;
			KeySet keys;
			if (_mode == StorageMode.Inline)
				VerifyInlineStores(out keys, out a, out b);
			else
			{
				VerifyHeap(out keys, out a, out b);
				a &= _ciphers.Length == WordCountForLength(_length);
				b &= _ciphersB.Length == WordCountForLength(_length);
			}
			if (!a || !b)
				operation.Observe();
			if (!a && !b)
				return SecureReadStatus.Invalid;
			if (!measure)
			{
				if (destination.Length < _length)
					return SecureReadStatus.DestinationTooSmall;
				var target = destination.Slice(0, _length);
				try
				{
					if (!a)
						keys = Vault.DeriveProcessKeys(_saltB);
					if (_mode == StorageMode.Heap)
						DecodeInto(keys, a ? _salt : _saltB, a ? _ciphers : _ciphersB, target);
					else if (a)
						DecodeInline(target, keys);
					else
					{
						Span<ulong> words = stackalloc ulong[InlineCapacity / 4];
						CopyInlineWords(words, true);
						DecodeInto(keys, _saltB, words, target);
					}
				}
				catch
				{
					target.Clear();
					throw;
				}
			}
			count = _length;
			return a && b ? SecureReadStatus.Valid : SecureReadStatus.Recovered;
		}

		private void RecoverInto(
			Span<char> destination,
			bool primaryValid,
			ReadOnlySpan<ulong> words,
			in KeySet keys
		)
		{
			DecodeInto(keys, primaryValid ? _salt : _saltB, words, destination);
			ReadOnlySpan<char> plain = destination.Slice(0, _length);
			if (_mode == StorageMode.Inline)
				SealInlineBackup(plain, primaryValid, Vault.RandomSalt());
			else if (primaryValid)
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
			// Authenticate both complete stores before comparing any plaintext.
			// Keep the original ordered recovery path on any irregularity.
#if UNITY_5_3_OR_NEWER
			if (
				_mode == StorageMode.Inline
				&& other._mode == StorageMode.Inline
				&& (uint)_length <= InlineCapacity
				&& (uint)other._length <= InlineCapacity
			)
			{
				VerifyInlineStores(out KeySet a, out bool primaryA, out bool backupA);
				if (primaryA && backupA)
				{
					other.VerifyInlineStores(out KeySet b, out bool primaryB, out bool backupB);
					if (primaryB && backupB)
					{
						if (_length != other._length)
							return false;
						int count = WordCountForLength(_length);
						for (int i = 0; i < count; i++)
						{
							ulong delta = OpenInline(i, a) ^ other.OpenInline(i, b);
							int remaining = _length - 4 * i;
							if (remaining < 4)
								delta &= (1UL << (16 * remaining)) - 1;
							if (delta != 0)
								return false;
						}
						return true;
					}
				}
			}
#endif
			if (
				HasValidHeapShape()
				&& other.HasValidHeapShape()
				&& TryVerifiedHeap(out KeySet left)
				&& other.TryVerifiedHeap(out KeySet right)
			)
			{
				if (_length != other._length)
					return false;
				int full = _length / 4;
				for (int i = 0; i < full; i++)
					if (OpenAt(i, left) != other.OpenAt(i, right))
						return false;
				int tail = _length % 4;
				return tail == 0
					|| (
						(OpenAt(full, left) ^ other.OpenAt(full, right))
						& ((1UL << (tail * 16)) - 1)
					) == 0;
			}
			return EqualsBuffered(other);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private ulong OpenInline(int i, in KeySet k)
		{
			ulong c = i switch
			{
				0 => _w0,
				1 => _w1,
				2 => _w2,
				_ => _w3,
			};
			return Vault.OpenWord(c, k) ^ Vault.MixStream(_salt, (ulong)i);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private ulong OpenAt(int index, in KeySet keys) =>
			Vault.OpenWord(_ciphers[index], keys) ^ Vault.MixStream(_salt, (ulong)index);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool TryVerifiedHeap(out KeySet primary)
		{
			VerifyHeap(out primary, out bool okA, out bool okB);
			return okA && okB;
		}

		private bool EqualsBuffered(SecureString other)
		{
			int length = CheckedBufferLength();
			char[]? rented = null;
			Span<char> plain =
				length <= 256
					? stackalloc char[length]
					: (rented = ArrayPool<char>.Shared.Rent(length)).AsSpan(0, length);
			try
			{
				CopyTo(plain);
				return other.SequenceEqual(plain);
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

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private int CheckedBufferLength()
		{
			if (IsUnset)
			{
				return 0;
			}
			if (!CanStackDecrypt())
			{
				Vault.ThrowTampered();
			}
			return _length;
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
			if (HasValidHeapShape() && TryVerifiedHeap(out KeySet keys))
			{
				if (_length != value.Length)
					return false;
				int full = _length / 4;
				for (int i = 0; i < full; i++)
					if (OpenAt(i, keys) != ReadWord(value, i * 4))
						return false;
				int tail = _length % 4;
				return tail == 0
					|| (OpenAt(full, keys) & ((1UL << (tail * 16)) - 1))
						== ReadWord(value, full * 4);
			}
			int length = CheckedBufferLength();
			char[]? rented = null;
			Span<char> plain =
				length <= 256
					? stackalloc char[length]
					: (rented = ArrayPool<char>.Shared.Rent(length)).AsSpan(0, length);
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
			if (IsUnset)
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
			Span<char> buffer = stackalloc char[CheckedBufferLength()];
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
			if (IsUnset)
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
			Span<char> buffer = stackalloc char[CheckedBufferLength()];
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
			if (IsUnset)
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
			Span<char> buffer = stackalloc char[CheckedBufferLength()];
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
			if (IsUnset)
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
			Span<char> buffer = stackalloc char[CheckedBufferLength()];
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
			if (IsUnset)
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
			if (IsUnset)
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
			if (IsUnset)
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
			if (IsUnset)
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
				_ => throw new ArgumentException(
					"Object must be of type SecureString.",
					nameof(obj)
				),
			};

		/// <summary>Returns the hash code of the decrypted value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode()
		{
			if (_mode == StorageMode.Inline && (uint)_length <= InlineCapacity)
			{
				VerifyInlineStores(out KeySet keys, out bool okA, out bool okB);
				if (okA && okB)
				{
					int h = 17;
					for (int i = 0; i < _length; i += 4)
						h = HashWord(h, OpenInline(i / 4, keys), _length - i);
					return h;
				}
			}
			else if (HasValidHeapShape() && TryVerifiedHeap(out KeySet primary))
			{
				int h = 17;
				for (int i = 0; i < _ciphers.Length; i++)
					h = HashWord(h, OpenAt(i, primary), _length - 4 * i);
				return h;
			}
			return BufferedHash();
		}

		// Expand four steps of h = 31*h + c, retaining the original overflow semantics.
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static int HashWord(int h, ulong word, int remaining)
		{
			unchecked
			{
				if (remaining >= 4)
					return h * 923521
						+ 29791 * (char)word
						+ 961 * (char)(word >> 16)
						+ 31 * (char)(word >> 32)
						+ (char)(word >> 48);
				for (int j = 0; j < remaining; j++)
					h = h * 31 + (char)(word >> (16 * j));
				return h;
			}
		}

		private int BufferedHash()
		{
			int length = CheckedBufferLength();
			char[]? rented = null;
			Span<char> plain =
				length <= 256
					? stackalloc char[length]
					: (rented = ArrayPool<char>.Shared.Rent(length)).AsSpan(0, length);
			try
			{
				CopyTo(plain);
				int hash = 17;
				foreach (char c in plain)
					hash = unchecked(hash * 31 + c);
				return hash;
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
		public static SecureString operator +(SecureString a, SecureString b)
		{
			if (
				!a.CanStackDecrypt()
				|| !b.CanStackDecrypt()
				|| a._length > int.MaxValue - b._length
			)
				return new SecureString(a.Decrypted + b.Decrypted);
			int length = a._length + b._length;
			char[]? rented = null;
			Span<char> text =
				length <= 256
					? stackalloc char[length]
					: (rented = ArrayPool<char>.Shared.Rent(length)).AsSpan(0, length);
			try
			{
				a.CopyTo(text.Slice(0, a._length));
				b.CopyTo(text.Slice(a._length));
				return SealSpan(text);
			}
			finally
			{
				ClearConcat(text, rented);
			}
		}

		private SecureString ConcatPlain(string plain, bool first)
		{
			if (!CanStackDecrypt() || _length > int.MaxValue - plain.Length)
				return new SecureString(first ? plain + Decrypted : Decrypted + plain);
			int length = _length + plain.Length;
			char[]? rented = null;
			Span<char> text =
				length <= 256
					? stackalloc char[length]
					: (rented = ArrayPool<char>.Shared.Rent(length)).AsSpan(0, length);
			try
			{
				CopyTo(text.Slice(first ? plain.Length : 0, _length));
				plain.AsSpan().CopyTo(text.Slice(first ? 0 : _length));
				return SealSpan(text);
			}
			finally
			{
				ClearConcat(text, rented);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void ClearConcat(Span<char> text, char[]? rented)
		{
			CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(text));
			if (rented != null)
				ArrayPool<char>.Shared.Return(rented);
		}
	}
}
