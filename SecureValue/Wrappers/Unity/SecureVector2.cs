#nullable enable
#if UNITY_5_3_OR_NEWER
using System;
using UnityEngine;
using SecureValue;
using System.Runtime.CompilerServices;

namespace SecureValue.Unity
{
	/// <summary>Memory-encrypted <see cref="Vector2"/> (UnityEngine).</summary>
	[Serializable]
	public partial struct SecureVector2
		: ISecureSerialization,
			UnityEngine.ISerializationCallbackReceiver
	{
		private Cell _cell;

		/// <summary>Secures a Vector2 value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureVector2(Vector2 value)
		{
			_serialized = default;
			_cell = new Cell(Enc(value));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong Enc(Vector2 v) =>
			(ulong)(uint)BitConverter.SingleToInt32Bits(v.x)
			| ((ulong)(uint)BitConverter.SingleToInt32Bits(v.y) << 32);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static Vector2 Dec(ulong w) => new Vector2(Bits.ToFloat(w), Bits.ToFloat(w >> 32));

		/// <summary>Gets the decrypted plain value (default when never assigned).</summary>
		public Vector2 Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => Dec(_cell.Unprotect());
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out Vector2 value) => TryReadCore(out value, null);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal bool TryReadCore(out Vector2 value, SecureReadOperation? operation)
		{
			if (_cell.TryUnprotect(out ulong plain, operation))
			{
				value = Dec(plain);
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

		/// <summary>Converts a plain Vector2 value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureVector2(Vector2 value) => new SecureVector2(value);

		/// <summary>Converts back to the plain Vector2 value (decrypts on read).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator Vector2(SecureVector2 value) => value.Decrypted;

		/// <summary>Compares this value with another secured Vector2 for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureVector2 other) => ComponentsEqual(Decrypted, other.Decrypted);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool ComponentsEqual(Vector2 left, Vector2 right)
		{
			return left.x.Equals(right.x) && left.y.Equals(right.y);
		}

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureVector2 other && Equals(other);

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

		/// <summary>Tests two secured Vector2 values for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator ==(SecureVector2 left, SecureVector2 right) =>
			left.Decrypted == right.Decrypted;

		/// <summary>Tests two secured Vector2 values for inequality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator !=(SecureVector2 left, SecureVector2 right) =>
			left.Decrypted != right.Decrypted;

		/// <summary>Adds two secured Vector2 values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureVector2 operator +(SecureVector2 a, SecureVector2 b) =>
			new SecureVector2(a.Decrypted + b.Decrypted);

		/// <summary>Subtracts two secured Vector2 values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureVector2 operator -(SecureVector2 a, SecureVector2 b) =>
			new SecureVector2(a.Decrypted - b.Decrypted);

		/// <summary>Negates a secured Vector2 value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureVector2 operator -(SecureVector2 a) => new SecureVector2(-a.Decrypted);
	}
}
#endif
