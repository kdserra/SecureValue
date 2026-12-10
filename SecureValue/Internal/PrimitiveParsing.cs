#if NET7_0_OR_GREATER
#nullable enable
using System;
using System.Runtime.CompilerServices;

namespace SecureValue
{
	// Constrained calls also reach primitives that implement parsing explicitly.
	internal static class PrimitiveParsing
	{
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static T Parse<T>(string text, IFormatProvider? provider)
			where T : struct, IParsable<T> => T.Parse(text, provider);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool TryParse<T>(string? text, IFormatProvider? provider, out T result)
			where T : struct, IParsable<T> => T.TryParse(text, provider, out result);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static T Parse<T>(ReadOnlySpan<char> text, IFormatProvider? provider)
			where T : struct, ISpanParsable<T> => T.Parse(text, provider);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool TryParse<T>(
			ReadOnlySpan<char> text,
			IFormatProvider? provider,
			out T result
		)
			where T : struct, ISpanParsable<T> => T.TryParse(text, provider, out result);

#if NET8_0_OR_GREATER
		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static T Parse<T>(ReadOnlySpan<byte> text, IFormatProvider? provider)
			where T : struct, IUtf8SpanParsable<T> => T.Parse(text, provider);

		[MethodImpl(MethodImplOptions.AggressiveInlining)]
		internal static bool TryParse<T>(
			ReadOnlySpan<byte> text,
			IFormatProvider? provider,
			out T result
		)
			where T : struct, IUtf8SpanParsable<T> => T.TryParse(text, provider, out result);
#endif
	}
}
#endif
