#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace SecureValue
{
	/// <summary>
	/// One 64-bit secured cell: TWO independent copies (salt, encrypted payload,
	/// inline MAC tag each), so a tampered copy restores from the good one instead
	/// of throwing. Widened storage holds both copies with zero heap allocation.
	/// </summary>
	internal struct Cell
	{
		private ulong _salt;
		private ulong _cipher;
		private uint _tag;
		private ulong _saltB;
		private ulong _cipherB;
		private uint _tagB;

		/// <summary>
		/// Encrypts a plaintext word into both copies with independent fresh salts.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal Cell(ulong plain)
		{
			// Independent salts: the copies must never share encryption material,
			// or one flipped salt word would kill both (and identical plaintexts
			// would seal to identical ciphertext).
#if UNITY_5_3_OR_NEWER
			Vault.RandomSaltPair(out _salt, out _saltB);
			BlockCipher.Seal(plain, _salt, Keys.ProcessSet, out _cipher, out _tag);
#else
			// Interleaving the draws and seals schedules better on the .NET JIT.
			_salt = Vault.RandomSalt();
			BlockCipher.Seal(plain, _salt, Keys.ProcessSet, out _cipher, out _tag);
			_saltB = Vault.RandomSalt();
#endif
			BlockCipher.Seal(plain, _saltB, Keys.ProcessSet, out _cipherB, out _tagB);
		}

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public void Protect(ulong plain) => this = new Cell(plain);

		/// <summary>
		/// Verifies both copies' tags and decrypts. A singly-tampered value restores
		/// from the good copy (raising the tamper event) and re-seals the damaged
		/// copy from the recovered plaintext; a doubly-tampered value throws
		/// <see cref="TamperedException"/>, a never-assigned one reads 0.
		/// The fast path (both copies valid)
		/// never mutates.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public ulong Unprotect()
		{
			if (IsUnset)
				return 0UL;
			Keys.Derive(
				_salt,
				Keys.ProcessSet,
				out ulong k0,
				out ulong k1,
				out ulong k2,
				out ulong k3
			);
			bool okA = TagMatches(_salt, _cipher, _tag, k3);
			bool okB = TagMatches(_saltB, _cipherB, _tagB, Vault.DeriveProcessTagKey(_saltB));
			if (okA && okB)
			{
				return BlockCipher.DecryptCore(_cipher, k0, k1, k2, k3);
			}
			return Recover(okA, okB, new KeySet(k0, k1, k2, k3));
		}

		private ulong Recover(bool okA, bool okB, in KeySet primary)
		{
			if (okA)
			{
				ulong plain = BlockCipher.DecryptCore(_cipher, primary);
				// Heal before raising: a handler re-reading the value sees a
				// healthy cell instead of recursing into another event.
				ResealBackup(plain, backup: true);
				TamperingNotifier.Raise();
				return plain;
			}
			if (okB)
			{
				ulong plain = BlockCipher.DecryptCore(_cipherB, Vault.DeriveProcessKeys(_saltB));
				ResealBackup(plain, backup: false);
				TamperingNotifier.Raise();
				return plain;
			}
			Vault.ThrowTampered();
			return 0UL;
		}

		/// <summary>
		/// Tries to verify and decrypt without throwing. True with the good copy's
		/// value when at least one copy verifies (a singly-damaged copy is re-sealed
		/// from the recovered plaintext, exactly like <see cref="Unprotect"/>).
		/// Tampering still raises
		/// <see cref="TamperingNotifier.TamperingDetected"/>, once per damaged read.
		/// False with a zeroed value when both copies fail or were never assigned.
		/// Reassignment heals regardless.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		public bool TryUnprotect(out ulong plain, SecureReadOperation? operation = null)
		{
			if (IsUnset)
			{
				plain = 0UL;
				return false;
			}
			Keys.Derive(
				_salt,
				Keys.ProcessSet,
				out ulong k0,
				out ulong k1,
				out ulong k2,
				out ulong k3
			);
			bool okA = TagMatches(_salt, _cipher, _tag, k3);
			bool okB = TagMatches(_saltB, _cipherB, _tagB, Vault.DeriveProcessTagKey(_saltB));
			if (okA && okB)
			{
				plain = BlockCipher.DecryptCore(_cipher, k0, k1, k2, k3);
				return true;
			}
			return TryRecover(operation, okA, okB, new KeySet(k0, k1, k2, k3), out plain);
		}

		private bool TryRecover(
			SecureReadOperation? operation,
			bool okA,
			bool okB,
			in KeySet primary,
			out ulong plain
		)
		{
			if (okA || okB)
			{
				plain = okA
					? BlockCipher.DecryptCore(_cipher, primary)
					: BlockCipher.DecryptCore(_cipherB, Vault.DeriveProcessKeys(_saltB));
				if (operation == null)
				{
					ResealBackup(plain, backup: okA);
					TamperingNotifier.Raise();
				}
				else
					operation.Observe();
				return true;
			}
			if (operation == null)
				TamperingNotifier.Raise();
			else
				operation.Observe();
			plain = 0UL;
			return false;
		}

		/// <summary>
		/// Re-seals one copy from recovered plaintext with a fresh salt, healing a
		/// singly-tampered read. The surviving copy is untouched.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void ResealBackup(ulong plain, bool backup)
		{
			ulong salt = Vault.RandomSalt();
			(ulong cipher, uint tag) = Vault.Seal(plain, salt);
			if (backup)
			{
				_saltB = salt;
				_cipherB = cipher;
				_tagB = tag;
			}
			else
			{
				_salt = salt;
				_cipher = cipher;
				_tag = tag;
			}
		}

		/// <summary>
		/// Verifies one copy's tag without decrypting. All-zero words read as absent,
		/// never valid.
		/// </summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static bool TagMatches(ulong salt, ulong cipher, uint tag, ulong tagKey)
		{
			if (salt == 0UL && cipher == 0UL && tag == 0U)
			{
				return false;
			}
			return Mac.ComputeTag(cipher, tagKey) == tag;
		}

		/// <summary>Internal test hook: exposes the primary cipher word.</summary>
		internal ulong PeekCipher() => _cipher;

		internal const int WordCount = 6;

		/// <summary>True when never assigned.</summary>
		internal bool IsUnset
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
#if UNITY_5_3_OR_NEWER
			get =>
				_salt == 0UL
				&& _cipher == 0UL
				&& _tag == 0U
				&& _saltB == 0UL
				&& _cipherB == 0UL
				&& _tagB == 0U;
#else
			// Keep the usual nonzero salt check cheap and fold the remaining zero checks.
			get => _salt == 0UL && (_cipher | _tag | _saltB | _cipherB | _tagB) == 0UL;
#endif
		}

		/// <summary>Exports the raw cell words (salt, cipher, tag, backup salt, cipher, tag).</summary>
		internal void CopyWords(Span<ulong> dst)
		{
			dst[0] = _salt;
			dst[1] = _cipher;
			dst[2] = _tag;
			dst[3] = _saltB;
			dst[4] = _cipherB;
			dst[5] = _tagB;
		}

		/// <summary>Restores raw cell words previously produced by <see cref="CopyWords"/>.</summary>
		internal void RestoreWords(ReadOnlySpan<ulong> src)
		{
			_salt = src[0];
			_cipher = src[1];
			_tag = (uint)src[2];
			_saltB = src[3];
			_cipherB = src[4];
			_tagB = (uint)src[5];
		}

		/// <summary>
		/// Re-encrypts both copies with a caller-supplied per-save storage key, so saves
		/// load in any process. Layout: [salt, storageCipher, storageTag, backup salt,
		/// cipher, tag]; the caller appends the key words after the data words.
		/// </summary>
		internal void CopyStorageWords(Span<ulong> dst, in KeySet ks)
		{
			ulong plain = Unprotect();
			CopyOneStorageWord(_salt, plain, ks, dst, 0);
			CopyOneStorageWord(_saltB, plain, ks, dst, 3);
		}

		private static void CopyOneStorageWord(
			ulong salt,
			ulong plain,
			in KeySet ks,
			Span<ulong> dst,
			int offset
		)
		{
			KeySet rkS = Keys.Derive(salt, ks);
			ulong cipherS = Vault.SealWord(plain, rkS);
			dst[offset] = salt;
			dst[offset + 1] = cipherS;
			// The tag covers the cipher AND the key words (short Mac inputs mix
			// rk.K3 only, so a cipher-only tag would leave ks.K0..K2 flips silent).
			Span<ulong> auth = stackalloc ulong[1 + KeySet.WordCount];
			auth[0] = cipherS;
			ks.CopyTo(auth.Slice(1));
			dst[offset + 2] = Vault.ComputeTag(auth, rkS);
		}

		/// <summary>
		/// Restores storage-form words with the key they were saved with.
		/// A singly-tampered save recovers from the good copy (raising the tamper
		/// event); a doubly-tampered save throws.
		/// </summary>
		internal void RestoreStorageWords(ReadOnlySpan<ulong> src, in KeySet ks)
		{
			bool okA = TryStorageCopy(src, 0, ks, out ulong plainA);
			bool okB = TryStorageCopy(src, 3, ks, out ulong plainB);
			if (okA && okB)
			{
				if (plainA != plainB)
					Vault.ThrowTampered();
				SealBoth(plainA, src[0], src[3]);
				return;
			}
			if (okA)
			{
				SealBoth(plainA, src[0], Vault.RandomSalt());
				TamperingNotifier.Raise();
				return;
			}
			if (okB)
			{
				SealBoth(plainB, Vault.RandomSalt(), src[3]);
				TamperingNotifier.Raise();
				return;
			}
			Vault.ThrowTampered();
		}

		private static bool TryStorageCopy(
			ReadOnlySpan<ulong> src,
			int offset,
			in KeySet ks,
			out ulong plain
		)
		{
			ulong salt = src[offset];
			ulong cipherS = src[offset + 1];
			ulong tagS = src[offset + 2];
			if (salt == 0UL && cipherS == 0UL && tagS == 0U)
			{
				plain = 0UL;
				return false;
			}
			KeySet rkS = Keys.Derive(salt, ks);
			Span<ulong> auth = stackalloc ulong[1 + KeySet.WordCount];
			auth[0] = cipherS;
			ks.CopyTo(auth.Slice(1));
			if (Vault.ComputeTag(auth, rkS) != tagS)
			{
				plain = 0UL;
				return false;
			}
			plain = Vault.OpenWord(cipherS, rkS);
			return true;
		}

		/// <summary>Seals both live copies from recovered plaintext, keeping each copy's salt.</summary>
		private void SealBoth(ulong plain, ulong saltA, ulong saltB)
		{
			_salt = saltA;
			BlockCipher.Seal(plain, _salt, Keys.ProcessSet, out _cipher, out _tag);
			_saltB = saltB;
			(_cipherB, _tagB) = Vault.Seal(plain, _saltB);
		}

		/// <summary>Internal test hook: flips a primary-cipher bit to simulate tampering.</summary>
		internal void CorruptForTesting() => _cipher ^= 1UL;

		/// <summary>Internal test hook: flips both ciphers to simulate unrecoverable tampering.</summary>
		internal void CorruptBothForTesting()
		{
			_cipher ^= 1UL;
			_cipherB ^= 1UL;
		}
	}
}
