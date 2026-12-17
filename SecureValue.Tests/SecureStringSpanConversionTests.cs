#nullable enable
using SecureValue;

namespace SecureValue.Tests
{
	/// <summary>
	/// Span-to-SecureString implicit conversions: both <c>Span&lt;char&gt;</c> and
	/// <c>ReadOnlySpan&lt;char&gt;</c> sources must bind (operator lookup does not chain
	/// the Span-to-ReadOnlySpan step, hence the twin overloads), while string and
	/// null sources must keep binding the pre-existing string conversion.
	/// </summary>
	public class SecureStringSpanConversionTests
	{
		[Fact]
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
				Assert.Equal(plain + suffix, (left + right).Decrypted);
				Assert.Equal(plain + suffix, (plain + right).Decrypted);
				Assert.Equal(plain + suffix, (left + suffix).Decrypted);
				Assert.Equal(plain, (left + default(SecureString)).Decrypted);
				int hash = 17;
				foreach (char c in plain)
					hash = unchecked(hash * 31 + c);
				Assert.Equal(hash, left.GetHashCode());
				ISecureSerialization boxed = new SecureString(
					"replace a previously assigned heap string"
				);
				boxed.LoadFromSerialized(((ISecureSerialization)left).SaveToSerialized());
				var restored = (SecureString)boxed;
				Assert.False(restored.IsUnset);
				Assert.Equal(plain, restored.Decrypted);
				Assert.Equal(hash, restored.GetHashCode());
			}
		}

		[Fact]
		public void IndependentCopiesCompareEveryUtf16Lane()
		{
			for (int length = 1; length <= 33; length++)
			{
				var chars = new char[length];
				for (int i = 0; i < length; i++)
					chars[i] = unchecked((char)(i * 43117));
				SecureString left = new string(chars);
				Assert.True(left.Equals(new SecureString(new string(chars))));
				Assert.True(left.SequenceEqual(chars.AsSpan()));
				for (int i = 0; i < length; i++)
				{
					chars[i] ^= (char)0x8000;
					Assert.False(left.Equals(new SecureString(new string(chars))));
					Assert.False(left.SequenceEqual(chars.AsSpan()));
					chars[i] ^= (char)0x8000;
				}
			}
		}

		[Fact]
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
				Assert.Equal("#" + plain + "#", new string(output));
				Assert.True(value.Equals(new SecureString(plain)));
				int hash = 17;
				foreach (char c in plain)
					hash = unchecked(hash * 31 + c);
				Assert.Equal(hash, value.GetHashCode());
			}
		}

		[Theory]
		[InlineData("")]
		[InlineData("a")]
		[InlineData("crown_01")]
		[InlineData("abcdefghijklmnop")]
		[InlineData("hello world, this is a longer string for testing spans!")]
		[InlineData("héllo wörld🌍")]
		public void ReadOnlySpanAssignment_RoundTrips(string plain)
		{
			ReadOnlySpan<char> span = plain.AsSpan();
			SecureString s = span;
			Assert.Equal(plain.Length, s.Length);
			Assert.Equal(plain, s.Decrypted);
			Assert.True(s.SequenceEqual(plain.AsSpan()));
		}

		[Theory]
		[InlineData("")]
		[InlineData("a")]
		[InlineData("crown_01")]
		[InlineData("abcdefghijklmnop")]
		[InlineData("hello world, this is a longer string for testing spans!")]
		public void SpanAssignment_RoundTrips(string plain)
		{
			Span<char> span = plain.ToCharArray().AsSpan();
			SecureString s = span;
			Assert.Equal(plain.Length, s.Length);
			Assert.Equal(plain, s.Decrypted);
		}

		[Fact]
		public void InlineStackallocAssignment_RoundTrips()
		{
			Span<char> buffer = stackalloc char[16];
			"wpn_excalibur_01".CopyTo(buffer);
			SecureString s = buffer;
			Assert.Equal("wpn_excalibur_01", s.Decrypted);
		}

		[Fact]
		public void EmptySpanAssignment_IsEmpty()
		{
			SecureString s = ReadOnlySpan<char>.Empty;
			Assert.Equal(0, s.Length);
			Assert.Equal(string.Empty, s.Decrypted);
		}

		[Fact]
		public void StringSources_StillBindStringConversion()
		{
			SecureString fromLiteral = "crown_01";
			Assert.Equal("crown_01", fromLiteral.Decrypted);

			string value = "crown_01";
			SecureString fromVar = value;
			Assert.Equal("crown_01", fromVar.Decrypted);

			Assert.Throws<ArgumentNullException>(() => (SecureString)(string)null!);
			Assert.Throws<ArgumentNullException>(() => new SecureString((string)null!));
		}

		[Fact]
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
			Assert.Equal(before, after);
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
