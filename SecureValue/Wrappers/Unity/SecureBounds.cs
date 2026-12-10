#nullable enable
#if UNITY_5_3_OR_NEWER
using System;
using UnityEngine;
using SecureValue;
using System.Runtime.CompilerServices;

namespace SecureValue.Unity
{
	/// <summary>Memory-encrypted <see cref="Bounds"/> (UnityEngine).</summary>
	[Serializable]
	public partial struct SecureBounds
		: ISecureSerialization,
			UnityEngine.ISerializationCallbackReceiver
	{
		private Cell128 _cellA;
		private Cell _cellB;
		private const int SizeKeyOffset = Cell128.WordCount + Cell.WordCount;
		private const int ExtentsKeyOffset = 3 * Cell.WordCount;

		/// <summary>Secures a Bounds value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public SecureBounds(Bounds value)
			: this(value.center, value.extents) { }

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private SecureBounds(Vector3 center, Vector3 dimensions)
		{
			_serialized = default;
			_cellA = default;
			_cellB = default;
			ProtectDimensions(center, dimensions);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void ProtectDimensions(Vector3 center, Vector3 dimensions)
		{
			_cellA.Protect(W(center.x, center.y), W(center.z, dimensions.x));
			_cellB.Protect(W(dimensions.y, dimensions.z));
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static ulong W(float x, float y) =>
			(ulong)(uint)BitConverter.SingleToInt32Bits(x)
			| ((ulong)(uint)BitConverter.SingleToInt32Bits(y) << 32);

		/// <summary>Gets the decrypted plain value (default when never assigned).</summary>
		public Bounds Decrypted
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get
			{
				(ulong lo, ulong hi) = _cellA.Unprotect();
				ulong rest = _cellB.Unprotect();
				return FromExtents(lo, hi, rest);
			}
		}

		/// <summary>Tries to decrypt without throwing. Returns false when never assigned or tampered; tampering still raises <see cref="TamperingNotifier.TamperingDetected"/>.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryDecrypt(out Bounds value)
		{
			bool okA = _cellA.TryUnprotect(out ulong lo, out ulong hi);
			bool okB = _cellB.TryUnprotect(out ulong rest);
			if (okA && okB)
			{
				value = FromExtents(lo, hi, rest);
				return true;
			}
			value = default;
			return false;
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static float F(ulong w) => BitConverter.Int32BitsToSingle(unchecked((int)(uint)w));

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool SameBits(float a, float b) =>
			BitConverter.SingleToInt32Bits(a) == BitConverter.SingleToInt32Bits(b);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static Bounds FromExtents(ulong lo, ulong hi, ulong rest) =>
			new Bounds
			{
				center = new Vector3(F(lo), F(lo >> 32), F(hi)),
				extents = new Vector3(F(hi >> 32), F(rest), F(rest >> 32)),
			};

		/// <summary>True when never assigned.</summary>
		public bool IsUnset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => _cellA.IsUnset && _cellB.IsUnset;
		}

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
			// cell would be lost with the box.
			LoadFromSerialized(_serialized);
		}

		uint[] ISecureSerialization.SaveToSerialized()
		{
			if (IsUnset)
			{
				return Array.Empty<uint>();
			}
			Bounds bounds = Decrypted;
			Vector3 size = bounds.size;
			Vector3 halfSize = size * 0.5f;
			Vector3 extents = bounds.extents;
			KeySet saveKey = Vault.NewStorageKey();
			if (
				SameBits(halfSize.x, extents.x)
				&& SameBits(halfSize.y, extents.y)
				&& SameBits(halfSize.z, extents.z)
			)
			{
				// Keep the released size-based format whenever it represents every extent.
				var legacy = new SecureBounds(bounds.center, size);
				Span<ulong> words = stackalloc ulong[SizeKeyOffset + KeySet.WordCount];
				legacy._cellA.CopyStorageWords(words, saveKey);
				legacy._cellB.CopyStorageWords(words.Slice(Cell128.WordCount), saveKey);
				saveKey.CopyTo(words.Slice(SizeKeyOffset));
				return SerializationFormat.Pack(words);
			}

			// Three authenticated (center, extent) pairs have a distinct payload length.
			Span<ulong> axes = stackalloc ulong[ExtentsKeyOffset + KeySet.WordCount];
			for (int i = 0; i < 3; i++)
			{
				Cell axis = default;
				axis.Protect(W(bounds.center[i], extents[i]));
				axis.CopyStorageWords(axes.Slice(i * Cell.WordCount), saveKey);
			}
			saveKey.CopyTo(axes.Slice(ExtentsKeyOffset));
			return SerializationFormat.Pack(axes);
		}

		void ISecureSerialization.LoadFromSerialized(uint[]? packed) => LoadFromSerialized(packed);

		private void LoadFromSerialized(uint[]? packed)
		{
			Span<ulong> axes = stackalloc ulong[ExtentsKeyOffset + KeySet.WordCount];
			if (SerializationFormat.TryUnpack(packed, axes))
			{
				KeySet key = KeySet.FromWords(axes.Slice(ExtentsKeyOffset));
				Vector3 center = default;
				Vector3 extents = default;
				for (int i = 0; i < 3; i++)
				{
					Cell axis = default;
					axis.RestoreStorageWords(axes.Slice(i * Cell.WordCount), key);
					ulong pair = axis.Unprotect();
					center[i] = F(pair);
					extents[i] = F(pair >> 32);
				}
				ProtectDimensions(center, extents);
				return;
			}
			Span<ulong> words = stackalloc ulong[SizeKeyOffset + KeySet.WordCount];
			if (!SerializationFormat.TryUnpack(packed, words))
			{
				this = default;
				return;
			}
			KeySet saveKey = KeySet.FromWords(words.Slice(SizeKeyOffset));
			SecureBounds legacy = default;
			legacy._cellA.RestoreStorageWords(words, saveKey);
			legacy._cellB.RestoreStorageWords(words.Slice(Cell128.WordCount), saveKey);
			Bounds fields = legacy.Decrypted;
			ProtectDimensions(fields.center, fields.extents * 0.5f);
		}

		/// <summary>Converts a plain Bounds value into its secured form.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator SecureBounds(Bounds value) => new SecureBounds(value);

		/// <summary>Converts back to the plain Bounds value (decrypts on read).</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static implicit operator Bounds(SecureBounds value) => value.Decrypted;

		/// <summary>Compares this value with another secured Bounds for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool Equals(SecureBounds other) => ComponentsEqual(Decrypted, other.Decrypted);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool ComponentsEqual(Bounds left, Bounds right)
		{
			return SecureVector3.ComponentsEqual(left.center, right.center)
				&& SecureVector3.ComponentsEqual(left.extents, right.extents);
		}

		/// <summary>Compares this value with another object for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override bool Equals(object? obj) => obj is SecureBounds other && Equals(other);

		/// <summary>Returns the hash code of the decrypted value.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override int GetHashCode() => Decrypted.GetHashCode();

		/// <summary>Returns the decrypted value as a string.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public override string ToString() => Decrypted.ToString();

		/// <summary>Tests two secured Bounds values for equality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator ==(SecureBounds left, SecureBounds right) =>
			left.Decrypted == right.Decrypted;

		/// <summary>Tests two secured Bounds values for inequality.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public static bool operator !=(SecureBounds left, SecureBounds right) =>
			left.Decrypted != right.Decrypted;
	}
}
#endif
