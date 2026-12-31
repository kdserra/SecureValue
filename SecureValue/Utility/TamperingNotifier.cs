#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;

namespace SecureValue
{
	/// <summary>
	/// Global notification for detected memory tampering. Raised just before
	/// a read throws <see cref="TamperedException"/>. Unset reads return
	/// default instead and never raise this.
	/// </summary>
	public static class TamperingNotifier
	{
		private static readonly object Gate = new object();

		// A reservation holds only an upper bound on subscription IDs, never listener references.
		private static readonly List<(long Id, Action Handler)> Listeners =
			new List<(long, Action)>();
		private static long nextId;
		private static volatile object session = new object();
		internal static object Session => session;

		private static int _dispatchCount;

		/// <summary>Per-process CSPRNG domain salt for the detection codes. </summary>
		private static readonly ulong _domainSalt = Keys.NewSaltWord();

		/// <summary>MAC-verified detection state, initialized with the process domain salt.</summary>
		private static uint _detectionHash = H(false);

		/// <summary>Maximum tamper-event dispatches per process run (storm bound).</summary>
		private const int MaxTamperDispatches = 1;

		/// <summary>Keyed state code.</summary>
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		private static uint H(bool detected) =>
			Mac.ComputeTag(detected ? 1UL : 0UL, Vault.DeriveProcessTagKey(_domainSalt));

		/// <summary>Gets whether tampering has been detected at any point during the process run.</summary>
		public static bool HasDetectedTampering
		{
			[MethodImpl(MethodImplOptions.AggressiveInlining)]
			get => Volatile.Read(ref _detectionHash) != H(false);
		}

		/// <summary>
		/// Raised when tampering is detected on any secured value.
		/// Delivery is capped at 1 dispatch per process run as a storm bound;
		/// reads still throw <see cref="TamperedException"/> when capped.
		/// Subscription is thread-safe: concurrent += / -= never lose a handler.
		/// The Unity Editor clears handlers before each Play Mode session begins.
		/// </summary>
		public static event Action TamperingDetected
		{
			add
			{
				if (value == null)
					return;
				lock (Gate)
					foreach (Action handler in value.GetInvocationList())
						Listeners.Add((++nextId, handler));
			}
			remove
			{
				if (value == null)
					return;
				var parts = value.GetInvocationList();
				lock (Gate)
				{
					// Delegate.Remove removes the last matching contiguous invocation list.
					for (int i = Listeners.Count - parts.Length; i >= 0; i--)
					{
						int j = 0;
						while (j < parts.Length && Listeners[i + j].Handler.Equals(parts[j]))
							j++;
						if (j == parts.Length)
						{
							Listeners.RemoveRange(i, j);
							break;
						}
					}
				}
			}
		}

#if UNITY_EDITOR
		[UnityEditor.InitializeOnLoadMethod]
		private static void RegisterPlayModeReset() =>
			UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeStateChanged;

		private static void OnPlayModeStateChanged(UnityEditor.PlayModeStateChange state)
		{
			// Clear the previous session even when domain reload is disabled.
			// Runtime startup callbacks can then subscribe in any phase.
			if (state != UnityEditor.PlayModeStateChange.ExitingEditMode)
			{
				return;
			}

			Reset(true);
		}
#endif

		private static bool Detect()
		{
			Volatile.Write(ref _detectionHash, H(true));
			if (_dispatchCount >= MaxTamperDispatches)
				return false;
			_dispatchCount++;
			return true;
		}

		internal static void Raise()
		{
			Action? handlers = null;
			lock (Gate)
			{
				if (!Detect())
					return;
				foreach (var entry in Listeners)
					handlers += entry.Handler;
			}
			handlers?.Invoke();
		}

		internal static long Reserve(object expected)
		{
			lock (Gate)
				return session == expected && Detect() ? nextId : 0;
		}

		internal static void Deliver(object expected, long cutoff)
		{
			long last = 0;
			while (true)
			{
				Action? handler = null;
				lock (Gate)
				{
					if (session != expected)
						return;
					foreach (var entry in Listeners)
					{
						if (entry.Id > cutoff)
							break;
						if (entry.Id <= last)
							continue;
						last = entry.Id;
						handler = entry.Handler;
						break;
					}
				}
				if (handler == null)
					return;
				handler();
			}
		}

		internal static void ResetThrottleForTesting() => Reset(false);

		private static void Reset(bool clear)
		{
			lock (Gate)
			{
				if (clear)
					Listeners.Clear();
				_dispatchCount = 0;
				Volatile.Write(ref _detectionHash, H(false));
				session = new object();
			}
		}
	}
}
