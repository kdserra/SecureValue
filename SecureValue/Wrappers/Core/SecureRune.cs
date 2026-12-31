#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace SecureValue
{
#if NET
	/// <summary>Memory-encrypted <see cref="System.Text.Rune"/> value.</summary>
	[Serializable]
	public partial struct SecureRune : ISecureSerialization
#if UNITY_5_3_OR_NEWER
			,
			UnityEngine.ISerializationCallbackReceiver
#endif
	{
		private Cell _cell;

		/// <summary>Secures a Rune value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureRune(System.Text.Rune value)
		{
#if UNITY_5_3_OR_NEWER
			_serialized = default;
#endif
			_cell = new Cell((ulong)value.Value);
		}

		/// <summary>Gets the decrypted plain value (default when never assigned).</summary>
		public System.Text.Rune Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => new System.Text.Rune((int)_cell.Unprotect());
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out System.Text.Rune value) => TryReadCore(out value, null);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal bool TryReadCore(out System.Text.Rune value, SecureReadOperation? operation)
		{
			if (_cell.TryUnprotect(out ulong plain, operation) && plain <= int.MaxValue)
			{
				return System.Text.Rune.TryCreate((int)plain, out value);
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
			Span<ulong> words = stackalloc ulong[10];
			KeySet saveKey = Vault.NewStorageKey();
			_cell.CopyStorageWords(words, saveKey);
			saveKey.CopyTo(words.Slice(6));
			return SerializationFormat.Pack(words);
		}

		void ISecureSerialization.LoadFromSerialized(uint[]? packed) => LoadFromSerialized(packed);

		private void LoadFromSerialized(uint[]? packed)
		{
			Span<ulong> words = stackalloc ulong[10];
			if (!SerializationFormat.TryUnpack(packed, words))
			{
				this = default;
				return;
			}
			KeySet saveKey = KeySet.FromWords(words.Slice(6));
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

		/// <summary>Converts a plain Rune value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureRune(System.Text.Rune value) => new SecureRune(value);

		/// <summary>Converts back to the plain Rune value (decrypts on read).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator System.Text.Rune(SecureRune value) => value.Decrypted;

		/// <summary>Compares this value with another secured Rune for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureRune other) => Decrypted == other.Decrypted;

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureRune other && Equals(other);

		/// <summary>Compares this value with another secured Rune.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(SecureRune other) => Decrypted.CompareTo(other.Decrypted);

		/// <summary>Compares this value with another object.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public int CompareTo(object? obj) =>
			obj switch
			{
				null => 1,
				SecureRune other => CompareTo(other),
				_ => throw new ArgumentException("Object must be of type SecureRune.", nameof(obj)),
			};

		/// <summary>Returns the hash code of the decrypted value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode() => Decrypted.GetHashCode();

		/// <summary>Returns the decrypted value as a string.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override string ToString() => Decrypted.ToString();

#if NET7_0_OR_GREATER
		/// <summary>Formats the decrypted value.</summary>
		string IFormattable.ToString(string? format, IFormatProvider? formatProvider) =>
			((IFormattable)Decrypted).ToString(format, formatProvider);
#endif

		/// <summary>Tests two secured Rune values for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator ==(SecureRune left, SecureRune right) => left.Equals(right);

		/// <summary>Tests two secured Rune values for inequality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator !=(SecureRune left, SecureRune right) => !left.Equals(right);

		/// <summary>Compares two secured Rune values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator <(SecureRune left, SecureRune right) =>
			left.Decrypted < right.Decrypted;

		/// <summary>Compares two secured Rune values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator <=(SecureRune left, SecureRune right) =>
			left.Decrypted <= right.Decrypted;

		/// <summary>Compares two secured Rune values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator >(SecureRune left, SecureRune right) =>
			left.Decrypted > right.Decrypted;

		/// <summary>Compares two secured Rune values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator >=(SecureRune left, SecureRune right) =>
			left.Decrypted >= right.Decrypted;
	}
#endif
}
