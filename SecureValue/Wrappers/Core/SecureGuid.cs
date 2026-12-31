#nullable enable
using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace SecureValue
{
	/// <summary>Memory-encrypted <see cref="Guid"/> value (128-bit payload).</summary>
	[Serializable]
	public partial struct SecureGuid : ISecureSerialization
#if UNITY_5_3_OR_NEWER
			,
			UnityEngine.ISerializationCallbackReceiver
#endif
	{
		private Cell128 _cell;

		// Guid's little-endian memory layout matches TryWriteBytes on these targets.
		[StructLayout(LayoutKind.Explicit)]
		private struct GuidBits
		{
			[FieldOffset(0)]
			internal Guid Value;

			[FieldOffset(0)]
			internal ulong Lo;

			[FieldOffset(8)]
			internal ulong Hi;
		}

		/// <summary>Secures a Guid value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureGuid(Guid value)
		{
#if UNITY_5_3_OR_NEWER
			_serialized = default;
#endif
			if (BitConverter.IsLittleEndian)
			{
				var bits = new GuidBits { Value = value };
				_cell = new Cell128(bits.Lo, bits.Hi);
				return;
			}
			Span<byte> bytes = stackalloc byte[16];
			value.TryWriteBytes(bytes);
			_cell = new Cell128(
				BinaryPrimitives.ReadUInt64LittleEndian(bytes),
				BinaryPrimitives.ReadUInt64LittleEndian(bytes.Slice(8))
			);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static Guid Unpack(ulong lo, ulong hi)
		{
			if (BitConverter.IsLittleEndian)
				return new GuidBits { Lo = lo, Hi = hi }.Value;
			Span<byte> bytes = stackalloc byte[16];
			BinaryPrimitives.WriteUInt64LittleEndian(bytes, lo);
			BinaryPrimitives.WriteUInt64LittleEndian(bytes.Slice(8), hi);
			return new Guid(bytes);
		}

		/// <summary>Gets the decrypted plain value (default when never assigned).</summary>
		public Guid Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				(ulong lo, ulong hi) = _cell.Unprotect();
				return Unpack(lo, hi);
			}
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out Guid value) => TryReadCore(out value, null);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal bool TryReadCore(out Guid value, SecureReadOperation? operation)
		{
			if (_cell.TryUnprotect(out ulong lo, out ulong hi, operation))
			{
				value = Unpack(lo, hi);
				return true;
			}
			value = default;
			return false;
		}

		/// <summary>True when never assigned.</summary>
		public bool IsUnset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _cell.IsUnset;
		}

		uint[] ISecureSerialization.SaveToSerialized()
		{
			if (IsUnset)
			{
				return Array.Empty<uint>();
			}
			Span<ulong> words = stackalloc ulong[12];
			KeySet saveKey = Vault.NewStorageKey();
			_cell.CopyStorageWords(words, saveKey);
			saveKey.CopyTo(words.Slice(8));
			return SerializationFormat.Pack(words);
		}

		void ISecureSerialization.LoadFromSerialized(uint[]? packed) => LoadFromSerialized(packed);

		private void LoadFromSerialized(uint[]? packed)
		{
			Span<ulong> words = stackalloc ulong[12];
			if (!SerializationFormat.TryUnpack(packed, words))
			{
				this = default;
				return;
			}
			KeySet saveKey = KeySet.FromWords(words.Slice(8));
			_cell.RestoreStorageWords(words, saveKey);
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
			// cell would be lost with the box.
			LoadFromSerialized(_serialized);
		}
#endif

		/// <summary>Converts a plain Guid value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureGuid(Guid value) => new SecureGuid(value);

		/// <summary>Converts back to the plain Guid value (decrypts on read).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator Guid(SecureGuid value) => value.Decrypted;

		/// <summary>Compares this value with another secured Guid for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureGuid other) => Decrypted == other.Decrypted;

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureGuid other && Equals(other);

		/// <summary>Compares this value with another secured Guid.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(SecureGuid other) => Decrypted.CompareTo(other.Decrypted);

		/// <summary>Compares this value with another object.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(object? obj) =>
			obj switch
			{
				null => 1,
				SecureGuid other => CompareTo(other),
				_ => throw new ArgumentException("Object must be of type SecureGuid.", nameof(obj)),
			};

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

		/// <summary>Tests two secured Guid values for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator ==(SecureGuid left, SecureGuid right) => left.Equals(right);

		/// <summary>Tests two secured Guid values for inequality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator !=(SecureGuid left, SecureGuid right) => !left.Equals(right);

#if NET7_0_OR_GREATER
		/// <summary>Compares two secured Guid values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator <(SecureGuid left, SecureGuid right) =>
			left.Decrypted < right.Decrypted;

		/// <summary>Compares two secured Guid values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator <=(SecureGuid left, SecureGuid right) =>
			left.Decrypted <= right.Decrypted;

		/// <summary>Compares two secured Guid values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator >(SecureGuid left, SecureGuid right) =>
			left.Decrypted > right.Decrypted;

		/// <summary>Compares two secured Guid values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator >=(SecureGuid left, SecureGuid right) =>
			left.Decrypted >= right.Decrypted;
#endif

		/// <summary>Parses a string into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureGuid Parse(string value) => new SecureGuid(Guid.Parse(value));

		/// <summary>Parses a string with the specified format into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureGuid ParseExact(string value, string format) =>
			new SecureGuid(Guid.ParseExact(value, format));

		/// <summary>Tries to parse a string into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryParse(string? value, out SecureGuid result)
		{
			if (Guid.TryParse(value, out Guid plain))
			{
				result = new SecureGuid(plain);
				return true;
			}
			result = default;
			return false;
		}

		/// <summary>Tries to parse a string with the specified format into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool TryParseExact(string? value, string? format, out SecureGuid result)
		{
			if (Guid.TryParseExact(value, format, out Guid plain))
			{
				result = new SecureGuid(plain);
				return true;
			}
			result = default;
			return false;
		}
	}
}
