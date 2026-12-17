#nullable enable
using System;
using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace SecureValue.Numerics
{
	/// <summary>Memory-encrypted <see cref="Matrix4x4"/>.</summary>
	[Serializable]
	public partial struct SecureMatrix4x4
		: ISecureSerialization
#if UNITY_5_3_OR_NEWER
			,
			UnityEngine.ISerializationCallbackReceiver
#endif
	{
		private Cell128 _cellA;
		private Cell128 _cellB;
		private Cell128 _cellC;
		private Cell128 _cellD;

		/// <summary>Secures a Matrix4x4 value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureMatrix4x4(Matrix4x4 m)
		{
#if UNITY_5_3_OR_NEWER
			_serialized = default;
#endif
			Span<ulong> salts = stackalloc ulong[8];
			Prng.NextEight(salts);
			_cellA = new Cell128(W(m.M11, m.M12), W(m.M13, m.M14), salts[0], salts[1]);
			_cellB = new Cell128(W(m.M21, m.M22), W(m.M23, m.M24), salts[2], salts[3]);
			_cellC = new Cell128(W(m.M31, m.M32), W(m.M33, m.M34), salts[4], salts[5]);
			_cellD = new Cell128(W(m.M41, m.M42), W(m.M43, m.M44), salts[6], salts[7]);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong W(float x, float y) =>
			(ulong)(uint)BitConverter.SingleToInt32Bits(x)
			| ((ulong)(uint)BitConverter.SingleToInt32Bits(y) << 32);

		/// <summary>Gets the decrypted plain value (default when never assigned).</summary>
		public Matrix4x4 Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				var a = _cellA.Unprotect();
				var b = _cellB.Unprotect();
				var c = _cellC.Unprotect();
				var d = _cellD.Unprotect();
				return new Matrix4x4(
					F(a.Lo),
					F(a.Lo >> 32),
					F(a.Hi),
					F(a.Hi >> 32),
					F(b.Lo),
					F(b.Lo >> 32),
					F(b.Hi),
					F(b.Hi >> 32),
					F(c.Lo),
					F(c.Lo >> 32),
					F(c.Hi),
					F(c.Hi >> 32),
					F(d.Lo),
					F(d.Lo >> 32),
					F(d.Hi),
					F(d.Hi >> 32)
				);
			}
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out Matrix4x4 value)
		{
			bool okA = _cellA.TryUnprotect(out ulong aLo, out ulong aHi);
			bool okB = _cellB.TryUnprotect(out ulong bLo, out ulong bHi);
			bool okC = _cellC.TryUnprotect(out ulong cLo, out ulong cHi);
			bool okD = _cellD.TryUnprotect(out ulong dLo, out ulong dHi);
			if (okA && okB && okC && okD)
			{
				value = new Matrix4x4(
					F(aLo),
					F(aLo >> 32),
					F(aHi),
					F(aHi >> 32),
					F(bLo),
					F(bLo >> 32),
					F(bHi),
					F(bHi >> 32),
					F(cLo),
					F(cLo >> 32),
					F(cHi),
					F(cHi >> 32),
					F(dLo),
					F(dLo >> 32),
					F(dHi),
					F(dHi >> 32)
				);
				return true;
			}
			value = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static float F(ulong w) => Bits.ToFloat(w);

		/// <summary>True when never assigned.</summary>
		public bool IsUnset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _cellA.IsUnset && _cellB.IsUnset && _cellC.IsUnset && _cellD.IsUnset;
		}

		uint[] ISecureSerialization.SaveToSerialized()
		{
			if (IsUnset)
			{
				return Array.Empty<uint>();
			}
			Span<ulong> words = stackalloc ulong[36];
			KeySet saveKey = Vault.NewStorageKey();
			_cellA.CopyStorageWords(words, saveKey);
			_cellB.CopyStorageWords(words.Slice(8), saveKey);
			_cellC.CopyStorageWords(words.Slice(16), saveKey);
			_cellD.CopyStorageWords(words.Slice(24), saveKey);
			saveKey.CopyTo(words.Slice(32));
			return SerializationFormat.Pack(words);
		}

		void ISecureSerialization.LoadFromSerialized(uint[]? packed) => LoadFromSerialized(packed);

		private void LoadFromSerialized(uint[]? packed)
		{
			Span<ulong> words = stackalloc ulong[36];
			if (!SerializationFormat.TryUnpack(packed, words))
			{
				this = default;
				return;
			}
			KeySet saveKey = KeySet.FromWords(words.Slice(32));
			// Commit only after every cell has verified, including on overwrite.
			var restored = this;
			restored._cellA.RestoreStorageWords(words, saveKey);
			restored._cellB.RestoreStorageWords(words.Slice(8), saveKey);
			restored._cellC.RestoreStorageWords(words.Slice(16), saveKey);
			restored._cellD.RestoreStorageWords(words.Slice(24), saveKey);
			this = restored;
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

		/// <summary>Converts a plain Matrix4x4 value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureMatrix4x4(Matrix4x4 value) =>
			new SecureMatrix4x4(value);

		/// <summary>Converts back to the plain Matrix4x4 value (decrypts on read).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator Matrix4x4(SecureMatrix4x4 value) => value.Decrypted;

		/// <summary>Compares this value with another secured Matrix4x4 for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureMatrix4x4 other)
		{
			Matrix4x4 left = Decrypted;
			Matrix4x4 right = other.Decrypted;
			return left.M11.Equals(right.M11)
				&& left.M12.Equals(right.M12)
				&& left.M13.Equals(right.M13)
				&& left.M14.Equals(right.M14)
				&& left.M21.Equals(right.M21)
				&& left.M22.Equals(right.M22)
				&& left.M23.Equals(right.M23)
				&& left.M24.Equals(right.M24)
				&& left.M31.Equals(right.M31)
				&& left.M32.Equals(right.M32)
				&& left.M33.Equals(right.M33)
				&& left.M34.Equals(right.M34)
				&& left.M41.Equals(right.M41)
				&& left.M42.Equals(right.M42)
				&& left.M43.Equals(right.M43)
				&& left.M44.Equals(right.M44);
		}

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureMatrix4x4 other && Equals(other);

		/// <summary>Returns the hash code of the decrypted value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode() => Decrypted.GetHashCode();

		/// <summary>Returns the decrypted value as a string.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override string ToString() => Decrypted.ToString();

		/// <summary>Tests two secured Matrix4x4 values for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator ==(SecureMatrix4x4 left, SecureMatrix4x4 right) =>
			left.Decrypted == right.Decrypted;

		/// <summary>Tests two secured Matrix4x4 values for inequality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator !=(SecureMatrix4x4 left, SecureMatrix4x4 right) =>
			left.Decrypted != right.Decrypted;

		/// <summary>Adds two secured Matrix4x4 values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureMatrix4x4 operator +(SecureMatrix4x4 a, SecureMatrix4x4 b) =>
			new SecureMatrix4x4(a.Decrypted + b.Decrypted);

		/// <summary>Subtracts two secured Matrix4x4 values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureMatrix4x4 operator -(SecureMatrix4x4 a, SecureMatrix4x4 b) =>
			new SecureMatrix4x4(a.Decrypted - b.Decrypted);

		/// <summary>Negates a secured Matrix4x4 value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureMatrix4x4 operator -(SecureMatrix4x4 a) =>
			new SecureMatrix4x4(-a.Decrypted);

		/// <summary>Multiplies two secured Matrix4x4 values.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static SecureMatrix4x4 operator *(SecureMatrix4x4 a, SecureMatrix4x4 b) =>
			new SecureMatrix4x4(a.Decrypted * b.Decrypted);
	}
}
