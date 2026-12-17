#nullable enable
using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;

namespace SecureValue.Numerics
{
	/// <summary>
	/// Memory-encrypted <see cref="BigInteger"/> value.
	/// Allocates by nature of BigInteger; every primitive wrapper is allocation-free.
	/// </summary>
	[Serializable]
	public partial struct SecureBigInteger
		: ISecureSerialization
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

		/// <summary>True when never assigned.</summary>
		public bool IsUnset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _ciphers == null && _ciphersB == null;
		}

		uint[] ISecureSerialization.SaveToSerialized()
		{
			if (_ciphers == null && _ciphersB == null)
			{
				return Array.Empty<uint>();
			}
			KeySet keysA = Vault.DeriveProcessKeys(_salt);
			KeySet keysB = Vault.DeriveProcessKeys(_saltB);
			if (
				_ciphers == null
				|| _ciphersB == null
				|| _ciphers.Length != _ciphersB.Length
				|| !ValidPair(keysA, keysB)
			)
			{
				_ = Decrypted;
				keysA = Vault.DeriveProcessKeys(_salt);
				keysB = Vault.DeriveProcessKeys(_saltB);
			}
			int offset = SerializationFormat.PackedCopyLength(_ciphers!.Length);
			uint[] packed = new uint[
				checked(offset + SerializationFormat.PackedCopyLength(_ciphersB!.Length))
			];
			SerializationFormat.PackCopy(packed.AsSpan(0, offset), _salt, _ciphers, keysA);
			SerializationFormat.PackCopy(packed.AsSpan(offset), _saltB, _ciphersB, keysB);
			return packed;
		}

		void ISecureSerialization.LoadFromSerialized(uint[]? packed) => LoadFromSerialized(packed);

		private void LoadFromSerialized(uint[]? packed)
		{
			// Dual halves, each [salt, ciphers, tag, key].
			// Minimum: 2 * (2 * (0 + 2 + KeySet.WordCount)) = 24 uints.
			if (packed == null || packed.Length < 24 || (packed.Length % 4 != 0))
			{
				this = default;
				return;
			}
			int halfUints = packed.Length / 2;
			int cipherCount = halfUints / 2 - 2 - KeySet.WordCount;
			if (cipherCount == 0)
			{
				// No words: mirrors the single-copy path (null ciphers read as
				// default). Real saves always carry at least one word.
				_ciphers = null!;
				_tag = Vault.ComputeTag(Span<ulong>.Empty, Vault.DeriveProcessKeys(_salt));
				_ciphersB = null!;
				_tagB = Vault.ComputeTag(Span<ulong>.Empty, Vault.DeriveProcessKeys(_saltB));
				return;
			}
			bool okA = TryParseHalf(
				packed,
				0,
				cipherCount,
				out ulong saltA,
				out ulong[] cA,
				out uint tagA
			);
			bool okB = TryParseHalf(
				packed,
				halfUints,
				cipherCount,
				out ulong saltB,
				out ulong[] cB,
				out uint tagB
			);
			if (okA && okB)
			{
				_salt = saltA;
				_ciphers = cA;
				_tag = tagA;
				_saltB = saltB;
				_ciphersB = cB;
				_tagB = tagB;
				return;
			}
			if (okA)
			{
				_salt = saltA;
				_ciphers = cA;
				_tag = tagA;
				_saltB = Vault.RandomSalt();
				(_ciphersB, _tagB) = SealWords(
					Decode(saltA, cA, Vault.DeriveProcessKeys(saltA)),
					_saltB
				);
				TamperingNotifier.Raise();
				return;
			}
			if (okB)
			{
				_saltB = saltB;
				_ciphersB = cB;
				_tagB = tagB;
				_salt = Vault.RandomSalt();
				(_ciphers, _tag) = SealWords(
					Decode(saltB, cB, Vault.DeriveProcessKeys(saltB)),
					_salt
				);
				TamperingNotifier.Raise();
				return;
			}
			Vault.ThrowTampered();
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TryParseHalf(
			uint[] packed,
			int offset,
			int cipherCount,
			out ulong salt,
			out ulong[] ciphers,
			out uint tag
		)
		{
			ciphers = new ulong[cipherCount];
			if (
				!SerializationFormat.TryUnpackCopy(
					packed,
					offset,
					ciphers,
					out salt,
					out KeySet rkP
				)
			)
			{
				ciphers = null!;
				tag = 0;
				return false;
			}
			tag = Vault.ComputeTag(ciphers, rkP);
			return true;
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

		/// <summary>Secures a BigInteger value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureBigInteger(BigInteger value)
		{
			int size = checked((value.GetByteCount() + 7) & ~7);
			if (size > 256)
			{
				this = SealLarge(value, size);
				return;
			}
			Span<byte> bytes = stackalloc byte[size];
			try
			{
				this = new SecureBigInteger(value, bytes);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(bytes);
			}
		}

		private static SecureBigInteger SealLarge(BigInteger value, int size)
		{
			byte[] rented = ArrayPool<byte>.Shared.Rent(size);
			Span<byte> bytes = rented.AsSpan(0, size);
			try
			{
				return new SecureBigInteger(value, bytes);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(bytes);
				ArrayPool<byte>.Shared.Return(rented);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private SecureBigInteger(BigInteger value, Span<byte> bytes)
		{
#if UNITY_5_3_OR_NEWER
			_serialized = default;
#endif
			Vault.RandomSaltPair(out _salt, out _saltB);
			WritePadded(value, bytes);
			int count = bytes.Length / 8;
			_ciphers = new ulong[count];
			_ciphersB = new ulong[count];
			KeySet a = Vault.DeriveProcessKeys(_salt);
			KeySet b = Vault.DeriveProcessKeys(_saltB);
			for (int i = 0; i < count; i++)
			{
				ulong word = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(i * 8));
				_ciphers[i] = Vault.SealWord(word ^ Vault.MixStream(_salt, (ulong)i), a);
				_ciphersB[i] = Vault.SealWord(word ^ Vault.MixStream(_saltB, (ulong)i), b);
			}
			Mac.ComputePair(_ciphers, _ciphersB, a.K0, b.K0, a.K3, b.K3, out _tag, out _tagB);
		}

		private static (ulong[] ciphers, uint tag) SealWords(BigInteger value, ulong salt)
		{
			int size = checked((value.GetByteCount() + 7) & ~7);
			byte[]? rented = null;
			Span<byte> bytes =
				size <= 256
					? stackalloc byte[size]
					: (rented = ArrayPool<byte>.Shared.Rent(size)).AsSpan(0, size);
			try
			{
				WritePadded(value, bytes);
				return SealBytes(bytes, salt);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(bytes);
				if (rented != null)
					ArrayPool<byte>.Shared.Return(rented);
			}
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static void WritePadded(BigInteger value, Span<byte> bytes)
		{
			if (!value.TryWriteBytes(bytes, out int written))
				throw new InvalidOperationException("BigInteger exceeded its signed byte count.");
			bytes.Slice(written).Fill(value.Sign < 0 ? (byte)0xFF : (byte)0);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static (ulong[] ciphers, uint tag) SealBytes(ReadOnlySpan<byte> bytes, ulong salt)
		{
			KeySet rk = Vault.DeriveProcessKeys(salt);
			ulong[] ciphers = new ulong[bytes.Length / 8];
			for (int i = 0; i < ciphers.Length; i++)
			{
				ulong w = BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(i * 8));
				ciphers[i] = Vault.SealWord(w ^ Vault.MixStream(salt, (ulong)i), rk);
			}
			return (ciphers, Vault.ComputeTag(ciphers, rk));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private bool ValidPair(in KeySet a, in KeySet b)
		{
			Mac.ComputePair(
				_ciphers,
				_ciphersB,
				a.K0,
				b.K0,
				a.K3,
				b.K3,
				out uint tagA,
				out uint tagB
			);
			return tagA == _tag && tagB == _tagB;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool Verify(ulong[]? ciphers, ulong salt, uint tag, out KeySet rk)
		{
			// The derived keys are handed to the winning decode, so a read pays
			// one derivation per copy instead of two.
			rk = Vault.DeriveProcessKeys(salt);
			return ciphers != null && Vault.ComputeTag(ciphers, rk) == tag;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static BigInteger Decode(ulong salt, ulong[] ciphers, in KeySet rk)
		{
			int size = checked(ciphers.Length * 8);
			byte[]? rented = null;
			Span<byte> bytes =
				size <= 256
					? stackalloc byte[size]
					: (rented = ArrayPool<byte>.Shared.Rent(size)).AsSpan(0, size);
			try
			{
				for (int i = 0; i < ciphers.Length; i++)
				{
					ulong w = Vault.OpenWord(ciphers[i], rk) ^ Vault.MixStream(salt, (ulong)i);
					BinaryPrimitives.WriteUInt64LittleEndian(bytes.Slice(i * 8), w);
				}
				return new BigInteger(bytes);
			}
			finally
			{
				CryptographicOperations.ZeroMemory(bytes);
				if (rented != null)
					ArrayPool<byte>.Shared.Return(rented);
			}
		}

		/// <summary>Gets the decrypted plain value. Zero when never assigned.</summary>
		public BigInteger Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				if (_ciphers == null && _ciphersB == null)
				{
					return default;
				}
				VerifyStores(out KeySet rkA, out bool okA, out bool okB);
				if (okA && okB)
				{
					return Decode(_salt, _ciphers!, rkA);
				}
				if (okA || okB)
					return Recover(okA, rkA);
				Vault.ThrowTampered();
				return default;
			}
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out BigInteger value)
		{
			if (_ciphers == null && _ciphersB == null)
			{
				value = default;
				return false;
			}
			VerifyStores(out KeySet rkA, out bool okA, out bool okB);
			if (okA && okB)
			{
				value = Decode(_salt, _ciphers!, rkA);
				return true;
			}
			if (okA || okB)
			{
				value = Recover(okA, rkA);
				return true;
			}
			TamperingNotifier.Raise();
			value = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void VerifyStores(out KeySet primary, out bool okA, out bool okB)
		{
			if (_ciphers == null || _ciphersB == null || _ciphers.Length != _ciphersB.Length)
			{
				okA = Verify(_ciphers, _salt, _tag, out primary);
				okB = Verify(_ciphersB, _saltB, _tagB, out _);
				return;
			}
			primary = Vault.DeriveProcessKeys(_salt);
			Mac.ComputePair(
				_ciphers,
				_ciphersB,
				primary.K0,
				Mixing.SplitMix(_saltB ^ Keys.K0),
				primary.K3,
				Vault.DeriveProcessTagKey(_saltB),
				out uint a,
				out uint b
			);
			okA = a == _tag;
			okB = b == _tagB;
		}

		private BigInteger Recover(bool primaryValid, in KeySet keysA)
		{
			BigInteger recovered = primaryValid
				? Decode(_salt, _ciphers!, keysA)
				: Decode(_saltB, _ciphersB!, Vault.DeriveProcessKeys(_saltB));
			if (primaryValid)
			{
				_saltB = Vault.RandomSalt();
				(_ciphersB, _tagB) = SealWords(recovered, _saltB);
			}
			else
			{
				_salt = Vault.RandomSalt();
				(_ciphers, _tag) = SealWords(recovered, _salt);
			}
			TamperingNotifier.Raise();
			return recovered;
		}

		/// <summary>Converts a plain BigInteger value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureBigInteger(BigInteger value) =>
			new SecureBigInteger(value);

		/// <summary>Converts a plain int value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureBigInteger(int value) =>
			new SecureBigInteger((BigInteger)value);

		/// <summary>Converts a plain uint value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureBigInteger(uint value) =>
			new SecureBigInteger((BigInteger)value);

		/// <summary>Converts a plain long value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureBigInteger(long value) =>
			new SecureBigInteger((BigInteger)value);

		/// <summary>Converts a plain ulong value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureBigInteger(ulong value) =>
			new SecureBigInteger((BigInteger)value);

		/// <summary>Converts back to the plain BigInteger value (decrypts on read).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator BigInteger(SecureBigInteger value) => value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its secured sbyte form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureSByte(SecureBigInteger value) =>
			new SecureSByte((sbyte)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured byte form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureByte(SecureBigInteger value) =>
			new SecureByte((byte)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured short form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureShort(SecureBigInteger value) =>
			new SecureShort((short)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured ushort form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureUShort(SecureBigInteger value) =>
			new SecureUShort((ushort)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured int form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureInt(SecureBigInteger value) =>
			new SecureInt((int)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured uint form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureUInt(SecureBigInteger value) =>
			new SecureUInt((uint)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured long form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureLong(SecureBigInteger value) =>
			new SecureLong((long)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured ulong form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureULong(SecureBigInteger value) =>
			new SecureULong((ulong)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured char form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureChar(SecureBigInteger value) =>
			new SecureChar((char)(int)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured float form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureFloat(SecureBigInteger value) =>
			new SecureFloat((float)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured double form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureDouble(SecureBigInteger value) =>
			new SecureDouble((double)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its secured decimal form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator SecureDecimal(SecureBigInteger value) =>
			new SecureDecimal((decimal)value.Decrypted);

		/// <summary>Converts a secured BigInteger value into its sbyte form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator sbyte(SecureBigInteger value) => (sbyte)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its byte form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator byte(SecureBigInteger value) => (byte)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its short form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator short(SecureBigInteger value) => (short)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its ushort form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator ushort(SecureBigInteger value) => (ushort)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its int form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator int(SecureBigInteger value) => (int)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its uint form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator uint(SecureBigInteger value) => (uint)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its long form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator long(SecureBigInteger value) => (long)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its ulong form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator ulong(SecureBigInteger value) => (ulong)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its char form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator char(SecureBigInteger value) => (char)(int)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its float form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator float(SecureBigInteger value) => (float)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its double form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator double(SecureBigInteger value) => (double)value.Decrypted;

		/// <summary>Converts a secured BigInteger value into its decimal form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static explicit operator decimal(SecureBigInteger value) => (decimal)value.Decrypted;

		/// <summary>Compares this value with another secured BigInteger for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureBigInteger other) => Decrypted.Equals(other.Decrypted);

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureBigInteger other && Equals(other);

		/// <summary>Returns the hash code of the decrypted value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode() => Decrypted.GetHashCode();

		/// <summary>Returns the decrypted value as a string.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override string ToString() => Decrypted.ToString();

		/// <summary>Returns the decrypted value formatted with the specified format.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public string ToString(string? format) => Decrypted.ToString(format);

		/// <summary>Returns the decrypted value formatted with the specified format and provider.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public string ToString(string? format, IFormatProvider? formatProvider) =>
			Decrypted.ToString(format, formatProvider);

		/// <summary>Compares this value with another secured BigInteger.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(SecureBigInteger other) => Decrypted.CompareTo(other.Decrypted);

		/// <summary>Compares this value with another object.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(object? obj) =>
			obj switch
			{
				null => 1,
				SecureBigInteger other => CompareTo(other),
				_ => throw new ArgumentException(
					"Object must be of type SecureBigInteger.",
					nameof(obj)
				),
			};

		/// <summary>Parses a string into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureBigInteger Parse(string value) =>
			new SecureBigInteger(BigInteger.Parse(value));

		/// <summary>Parses a string into its secured form with the specified style.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureBigInteger Parse(string value, NumberStyles style) =>
			new SecureBigInteger(BigInteger.Parse(value, style));

		/// <summary>Parses a string into its secured form with the specified provider.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureBigInteger Parse(string value, IFormatProvider? provider) =>
			new SecureBigInteger(BigInteger.Parse(value, provider));

		/// <summary>Parses a string into its secured form with the specified style and provider.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureBigInteger Parse(
			string value,
			NumberStyles style,
			IFormatProvider? provider
		) => new SecureBigInteger(BigInteger.Parse(value, style, provider));

		/// <summary>Tries to parse a string into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryParse(string? value, out SecureBigInteger result)
		{
			if (BigInteger.TryParse(value, out BigInteger plain))
			{
				result = new SecureBigInteger(plain);
				return true;
			}
			result = default;
			return false;
		}

		/// <summary>Tries to parse a string into its secured form with the specified style and provider.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryParse(
			string? value,
			NumberStyles style,
			IFormatProvider? provider,
			out SecureBigInteger result
		)
		{
			if (BigInteger.TryParse(value, style, provider, out BigInteger plain))
			{
				result = new SecureBigInteger(plain);
				return true;
			}
			result = default;
			return false;
		}
	}
}
