#nullable enable
using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace SecureValue
{
	/// <summary>Outcome of one immutable read. Only Valid and Recovered carry data.</summary>
	public enum SecureReadStatus
	{
		/// <summary>Integrity or representation validation failed.</summary>
		Invalid,

		/// <summary>Both protected stores verified.</summary>
		Valid,

		/// <summary>Never assigned. Distinct from assigned zero or empty.</summary>
		Unset,

		/// <summary>One store verified. The source still needs repair.</summary>
		Recovered,

		/// <summary>No characters written. The operation cannot succeed.</summary>
		DestinationTooSmall,
	}

	/// <summary>
	/// Create on the owner. Use one sequential reader thread on stable, retained storage.
	/// The reader must Complete in finally. After joining it the owner must Drain once,
	/// including on cancellation. Use separate operations on each side of shared storage.
	/// </summary>
	public sealed partial class SecureReadOperation
	{
		private readonly Thread owner = Thread.CurrentThread;
		private readonly object session = TamperingNotifier.Session;
		private Thread? reader;
		private bool recovered;
		private bool failed;
		private volatile bool complete;
		private bool drained;
		private long cutoff;

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private void Enter()
		{
			Thread thread = Thread.CurrentThread;
			if (reader == null)
				Interlocked.CompareExchange(ref reader, thread, null);
			if (reader != thread || complete)
				throw new InvalidOperationException("Use one reader thread until completion.");
			recovered = false;
		}

		private SecureReadStatus Status =>
			recovered ? SecureReadStatus.Recovered : SecureReadStatus.Valid;

		internal void Observe()
		{
			recovered = true;
			long reservation = TamperingNotifier.Reserve(session);
			if (reservation != 0)
				cutoff = reservation;
		}

		private SecureReadStatus Fail()
		{
			failed = true;
			return SecureReadStatus.Invalid;
		}

		/// <summary>Validates the protected length in UTF-16 code units without decoding text.</summary>
		public SecureReadStatus Measure(in SecureString source, out int length) =>
			ReadText(in source, default, true, out length);

		/// <summary>Validates before writing. Clear caller-owned scratch in finally. No partial result on failure.</summary>
		public SecureReadStatus Read(
			in SecureString source,
			Span<char> destination,
			out int charsWritten
		) => ReadText(in source, destination, false, out charsWritten);

		private SecureReadStatus ReadText(
			in SecureString source,
			Span<char> destination,
			bool measure,
			out int count
		)
		{
			Enter();
			try
			{
				var result = source.ReadShared(this, destination, measure, out count);
				if (
					result == SecureReadStatus.Invalid
					|| result == SecureReadStatus.DestinationTooSmall
				)
					Fail();
				return result;
			}
			catch
			{
				Fail();
				throw;
			}
		}

		/// <summary>End reader use permanently. Pass false on cancellation or aborted work. Failure is sticky.</summary>
		public void Complete(bool success)
		{
			Enter();
			failed |= !success;
			complete = true;
		}

		/// <summary>
		/// After reader exit, deliver once on the creating thread. Returns false on failed or stale work.
		/// Listener exceptions propagate and consume delivery. Never publish unless this returns true.
		/// </summary>
		public bool Drain()
		{
			if (Thread.CurrentThread != owner || !complete || drained)
				throw new InvalidOperationException(
					"Drain once on the owner after reader completion."
				);
			drained = true;
			if (cutoff != 0)
				TamperingNotifier.Deliver(session, cutoff);
			return !failed && session == TamperingNotifier.Session;
		}
	}
}
