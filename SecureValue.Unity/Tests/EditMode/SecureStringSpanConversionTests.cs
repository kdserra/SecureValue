#nullable enable
#if UNITY_EDITOR
using System;
using NUnit.Framework;
using SecureValue;

namespace SecureValue.Unity.Tests
{
	/// <summary>
	/// EditMode mirror of the xUnit SecureStringSpanConversionTests: span to
	/// SecureString implicit conversions (both Span and ReadOnlySpan sources),
	/// string/null source binding, and inline-length allocation freedom.
	/// </summary>
	public class SecureStringSpanConversionTests
	{
		[Test]
		public void ConcatHashAndLoadPreserveUtf16Boundaries()
		{
			foreach (
				int size in new[]
				{
					0,
					1,
					2,
					3,
					4,
					5,
					7,
					8,
					9,
					12,
					13,
					15,
					16,
					17,
					43,
					128,
					129,
					256,
					257,
					1024,
				}
			)
			{
				string plain = new string('\ud800', size);
				string suffix = "\0\udfffZ";
				SecureString left = plain,
					right = suffix;
				Assert.AreEqual(plain + suffix, (left + right).Decrypted);
				Assert.AreEqual(plain + suffix, (plain + right).Decrypted);
				Assert.AreEqual(plain + suffix, (left + suffix).Decrypted);
				Assert.AreEqual(plain, (left + default(SecureString)).Decrypted);
				int hash = 17;
				foreach (char c in plain)
					hash = unchecked(hash * 31 + c);
				Assert.AreEqual(hash, left.GetHashCode());
				ISecureSerialization boxed = new SecureString(
					"replace a previously assigned heap string"
				);
				boxed.LoadFromSerialized(((ISecureSerialization)left).SaveToSerialized());
				var restored = (SecureString)boxed;
				Assert.AreEqual(false, restored.IsUnset);
				Assert.AreEqual(plain, restored.Decrypted);
				Assert.AreEqual(hash, restored.GetHashCode());
			}
		}

		[Test]
		public void IndependentCopiesCompareEveryUtf16Lane()
		{
			for (int length = 1; length <= 33; length++)
			{
				var chars = new char[length];
				for (int i = 0; i < length; i++)
					chars[i] = unchecked((char)(i * 43117));
				SecureString left = new string(chars);
				Assert.IsTrue(left.Equals(new SecureString(new string(chars))));
				Assert.IsTrue(left.SequenceEqual(chars.AsSpan()));
				for (int i = 0; i < length; i++)
				{
					chars[i] ^= (char)0x8000;
					Assert.IsFalse(left.Equals(new SecureString(new string(chars))));
					Assert.IsFalse(left.SequenceEqual(chars.AsSpan()));
					chars[i] ^= (char)0x8000;
				}
			}
		}

		[Test]
		public void OffsetSlicesPreserveUtf16TailAndDestinationGuards()
		{
			var input = new char[521];
			for (int i = 0; i < input.Length; i++)
				input[i] = unchecked((char)(i * 43117));
			foreach (int length in new[] { 0, 1, 3, 4, 5, 15, 16, 17, 18, 19, 256, 257, 519 })
			{
				var plain = new string(input, 1, length);
				SecureString value = input.AsSpan(1, length);
				var output = new char[length + 2];
				Array.Fill(output, '#');
				value.CopyTo(output.AsSpan(1, length));
				Assert.AreEqual("#" + plain + "#", new string(output));
				Assert.IsTrue(value.Equals(new SecureString(plain)));
				int hash = 17;
				foreach (char c in plain)
					hash = unchecked(hash * 31 + c);
				Assert.AreEqual(hash, value.GetHashCode());
			}
		}

		[TestCase("")]
		[TestCase("a")]
		[TestCase("crown_01")]
		[TestCase("abcdefghijklmnop")]
		[TestCase("hello world, this is a longer string for testing spans!")]
		[TestCase("héllo wörld🌍")]
		public void ReadOnlySpanAssignment_RoundTrips(string plain)
		{
			ReadOnlySpan<char> span = plain.AsSpan();
			SecureString s = span;
			Assert.AreEqual(plain.Length, s.Length);
			Assert.AreEqual(plain, s.Decrypted);
			Assert.IsTrue(s.SequenceEqual(plain.AsSpan()));
		}

		[TestCase("")]
		[TestCase("a")]
		[TestCase("crown_01")]
		[TestCase("abcdefghijklmnop")]
		[TestCase("hello world, this is a longer string for testing spans!")]
		public void SpanAssignment_RoundTrips(string plain)
		{
			Span<char> span = plain.ToCharArray().AsSpan();
			SecureString s = span;
			Assert.AreEqual(plain.Length, s.Length);
			Assert.AreEqual(plain, s.Decrypted);
		}

		[Test]
		public void InlineStackallocAssignment_RoundTrips()
		{
			Span<char> buffer = stackalloc char[16];
			"wpn_excalibur_01".AsSpan().CopyTo(buffer);
			SecureString s = buffer;
			Assert.AreEqual("wpn_excalibur_01", s.Decrypted);
		}

		[Test]
		public void EmptySpanAssignment_IsEmpty()
		{
			SecureString s = ReadOnlySpan<char>.Empty;
			Assert.AreEqual(0, s.Length);
			Assert.AreEqual(string.Empty, s.Decrypted);
		}

		[Test]
		public void StringSources_StillBindStringConversion()
		{
			SecureString fromLiteral = "crown_01";
			Assert.AreEqual("crown_01", fromLiteral.Decrypted);

			string value = "crown_01";
			SecureString fromVar = value;
			Assert.AreEqual("crown_01", fromVar.Decrypted);

			Assert.Throws<System.ArgumentNullException>(() =>
			{
				_ = (SecureString)(string)null!;
			});
		}

		[Test]
		public void SpanAssignment_InlineLengthIsAllocationFree()
		{
			ReadOnlySpan<char> span = "allocation probe".AsSpan();
			Consume(span);
			GC.Collect();
			GC.WaitForPendingFinalizers();
			GC.Collect();
			long before = GC.GetAllocatedBytesForCurrentThread();
			Consume(span);
			long after = GC.GetAllocatedBytesForCurrentThread();
			Assert.AreEqual(before, after);
		}

		private static void Consume(ReadOnlySpan<char> span)
		{
			for (int i = 0; i < 1000; i++)
			{
				SecureString s = span;
				if (s.Length != span.Length)
				{
					throw new InvalidOperationException("Corrupted span conversion.");
				}
			}
		}
	}
}
#endif
