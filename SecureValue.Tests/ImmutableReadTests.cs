using System.Reflection;
using System.Runtime.CompilerServices;
using Xunit;

namespace SecureValue.Tests;

[Collection("TamperNotifier")]
public sealed class ImmutableReadTests
{
	public ImmutableReadTests() => TamperingNotifier.ResetThrottleForTesting();

	static SecureInt Damage(bool both = false)
	{
		object value = new SecureInt(99);
		const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
		var f = typeof(SecureInt).GetField("_cell", flags)!;
		object cell = f.GetValue(value)!;
		foreach (string name in both ? new[] { "_tag", "_tagB" } : new[] { "_tag" })
		{
			var tag = cell.GetType().GetField(name, flags)!;
			tag.SetValue(cell, (uint)tag.GetValue(cell)! ^ 1);
		}
		f.SetValue(value, cell);
		return (SecureInt)value;
	}

	static SecureReadOperation Pending(bool success = true)
	{
		var op = new SecureReadOperation();
		var value = Damage();
		Assert.Equal(SecureReadStatus.Recovered, op.Read(in value, out int n));
		Assert.Equal(99, n);
		op.Complete(success);
		return op;
	}

	[Fact]
	public void RemovalAndReattachmentDoNotRetarget()
	{
		int calls = 0;
		Action a = () => calls++;
		TamperingNotifier.TamperingDetected += a;
		var op = Pending();
		TamperingNotifier.TamperingDetected -= a;
		TamperingNotifier.TamperingDetected += a;
		try
		{
			Assert.True(op.Drain());
			Assert.Equal(0, calls);
		}
		finally
		{
			TamperingNotifier.TamperingDetected -= a;
		}
	}

	[Fact]
	public void CancelAfterDetectionStillDeliversAndReentryIsRejected()
	{
		SecureReadOperation? op = null;
		int calls = 0;
		Action second = () => calls += 10;
		Action first = () =>
		{
			calls++;
			Assert.Throws<InvalidOperationException>(() => op!.Drain());
			TamperingNotifier.TamperingDetected -= second;
		};
		TamperingNotifier.TamperingDetected += first;
		TamperingNotifier.TamperingDetected += second;
		try
		{
			op = Pending(false);
			Assert.False(op.Drain());
			Assert.Equal(1, calls);
		}
		finally
		{
			TamperingNotifier.TamperingDetected -= first;
			TamperingNotifier.TamperingDetected -= second;
		}
	}

	[Fact]
	public void OldSessionCannotPublishOrConsumeFreshBudget()
	{
		var late = new SecureReadOperation();
		var pending = Pending();
		TamperingNotifier.ResetThrottleForTesting();
		Assert.False(pending.Drain());
		Assert.Equal(SecureReadStatus.Recovered, late.Read(Damage(), out int _));
		late.Complete(true);
		Assert.False(late.Drain());
		Assert.False(TamperingNotifier.HasDetectedTampering);
		Assert.True(Pending().Drain());
		Assert.True(TamperingNotifier.HasDetectedTampering);
	}

	[Fact]
	public void ThrowingListenerConsumesDrain()
	{
		Action listener = () => throw new FormatException();
		TamperingNotifier.TamperingDetected += listener;
		try
		{
			var op = Pending();
			Assert.Throws<FormatException>(() => op.Drain());
			Assert.Throws<InvalidOperationException>(() => op.Drain());
		}
		finally
		{
			TamperingNotifier.TamperingDetected -= listener;
		}
	}

	[Fact]
	public void CompetingOrdinaryAndWorkerFaultsShareBudgetAndLatchFailure()
	{
		int calls = 0;
		int owner = Environment.CurrentManagedThreadId;
		Action listener = () =>
		{
			Assert.Equal(owner, Environment.CurrentManagedThreadId);
			calls++;
		};
		TamperingNotifier.TamperingDetected += listener;
		try
		{
			var a = Damage(true);
			var b = Damage(true);
			var op = new SecureReadOperation();
			using var barrier = new Barrier(2);
			Exception? error = null;
			var thread = new Thread(() =>
			{
				try
				{
					barrier.SignalAndWait();
					Assert.Equal(SecureReadStatus.Invalid, op.Read(in a, out int _));
					Assert.Equal(SecureReadStatus.Valid, op.Read(new SecureInt(0), out int _));
				}
				catch (Exception e)
				{
					error = e;
				}
				finally
				{
					op.Complete(true);
				}
			});
			thread.Start();
			barrier.SignalAndWait();
			Assert.Throws<TamperedException>(() => b.Decrypted);
			thread.Join();
			Assert.Null(error);
			Assert.False(op.Drain());
			Assert.Equal(1, calls);
		}
		finally
		{
			TamperingNotifier.TamperingDetected -= listener;
		}
	}

	[Fact]
	public void ShutdownJoinsBothCancelledReadersBeforeDelivery()
	{
		int calls = 0;
		var owner = Thread.CurrentThread;
		Action listener = () =>
		{
			Assert.Same(owner, Thread.CurrentThread);
			calls++;
		};
		TamperingNotifier.TamperingDetected += listener;
		var value = Damage();
		using var detected = new CountdownEvent(2);
		using var stop = new ManualResetEventSlim();
		var ops = new[] { new SecureReadOperation(), new SecureReadOperation() };
		var outcomes = new SecureReadStatus[2];
		var workers = Enumerable
			.Range(0, 2)
			.Select(i => new Thread(() =>
			{
				try
				{
					outcomes[i] = ops[i].Read(in value, out int _);
					detected.Signal();
					stop.Wait();
				}
				finally
				{
					ops[i].Complete(false);
				}
			}))
			.ToArray();
		try
		{
			foreach (var worker in workers)
				worker.Start();
			try
			{
				Assert.True(detected.Wait(TimeSpan.FromSeconds(10)));
				Assert.True(TamperingNotifier.HasDetectedTampering);
				Assert.Equal(0, calls);
				Assert.Throws<InvalidOperationException>(() => ops[0].Drain());
			}
			finally
			{
				stop.Set();
				foreach (var worker in workers)
					worker.Join();
				foreach (var op in ops)
					Assert.False(op.Drain());
			}
			Assert.All(outcomes, s => Assert.Equal(SecureReadStatus.Recovered, s));
			Assert.Equal(1, calls);
		}
		finally
		{
			TamperingNotifier.TamperingDetected -= listener;
		}
	}

	[Fact]
	public void ShortBufferPoisonsEvenAfterSuccessfulRetry()
	{
		var op = new SecureReadOperation();
		SecureString x = "hello";
		Assert.Equal(
			SecureReadStatus.DestinationTooSmall,
			op.Read(in x, Span<char>.Empty, out int n)
		);
		Assert.Equal(0, n);
		Assert.Equal(SecureReadStatus.Valid, op.Read(in x, new char[5], out _));
		op.Complete(true);
		Assert.False(op.Drain());
	}

	[Fact]
	public void OrdinaryHealingAndImmutableRecoveryRemainDistinct()
	{
		var x = Damage();
		var op = new SecureReadOperation();
		Assert.Equal(SecureReadStatus.Recovered, op.Read(in x, out int _));
		Assert.Equal(SecureReadStatus.Recovered, op.Read(in x, out int _));
		Assert.Equal(99, x.Decrypted);
		Assert.Equal(SecureReadStatus.Valid, op.Read(in x, out int _));
		op.Complete(true);
		Assert.True(op.Drain());
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	static WeakReference[] Released()
	{
		object model = new object();
		Action listener = () => GC.KeepAlive(model);
		TamperingNotifier.TamperingDetected += listener;
		var op = Pending();
		TamperingNotifier.TamperingDetected -= listener;
		Assert.True(op.Drain());
		return new[]
		{
			new WeakReference(listener),
			new WeakReference(op),
			new WeakReference(model),
		};
	}

	[Fact]
	public void NoRetainedOperationListenerOrModel()
	{
		var refs = Released();
		GC.Collect();
		GC.WaitForPendingFinalizers();
		GC.Collect();
		Assert.All(refs, item => Assert.False(item.IsAlive));
	}
}
