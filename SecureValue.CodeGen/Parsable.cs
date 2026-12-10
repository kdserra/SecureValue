// Parse/format interface members with BCL-parity inherited types.
// IParsable<TSelf>/ISpanParsable<TSelf> (#if
// NET7_0_OR_GREATER), IUtf8SpanFormattable/IUtf8SpanParsable<TSelf> (#if
// NET8_0_OR_GREATER), IEnumerable<char> for SecureString (all TFMs).
// Only Self variants exist: IParsable<T-plain> would collide (same signature
// modulo return). All static-abstract implementations are explicit, so they
// never compete in overload resolution; bodies are plain C# 9 — only the
// `static X ISome<S>.Y` declaration lines need C# 11, and those live inside
// the TFM guards. Span/UTF-8 parse dispatches to the matching
// primitive interface. IUtf8SpanParsable<TSelf> is standalone (it does NOT
// derive from ISpanParsable<TSelf>), so Rune needs no string/span Parse.
namespace SecureValue.CodeGen;

using System.Text;

internal static class Parsable
{
	private const string Inline = "\t\t[MethodImpl(MethodImplOptions.AggressiveInlining)]\n";

	private static string Doc(string text) => "\t\t/// <summary>" + text + "</summary>\n";

	/// <summary>Emits parse/format/enumerable members matching InterfacesFor (single gating point).</summary>
	public static void EmitFor(StringBuilder sb, WrapperSpec spec)
	{
		switch (spec.Kind)
		{
			case WrapperKind.Integral:
			case WrapperKind.Float:
			case WrapperKind.Char:
			case WrapperKind.Bool:
			case WrapperKind.DateTime:
			case WrapperKind.Guid:
			case WrapperKind.BigInteger:
			case WrapperKind.Complex:
				EmitParsePair(sb, spec, "NET7_0_OR_GREATER", "IParsable", "string");
				EmitParsePair(sb, spec, "NET7_0_OR_GREATER", "ISpanParsable", "ReadOnlySpan<char>");
				if (spec.Kind != WrapperKind.Bool && spec.Kind != WrapperKind.DateTime)
				{
					EmitParsePair(
						sb,
						spec,
						"NET8_0_OR_GREATER",
						"IUtf8SpanParsable",
						"ReadOnlySpan<byte>"
					);
				}
				if (spec.Kind != WrapperKind.Bool)
				{
					EmitUtf8Format(sb);
				}
				break;
			case WrapperKind.String:
				EmitEnumerable(sb, spec.SecureName);
				break;
			case WrapperKind.Rune:
				EmitUtf8Rune(sb, spec.SecureName);
				EmitUtf8Format(sb);
				break;
			default:
				break;
		}
	}

	private static void EmitParsePair(
		StringBuilder sb,
		WrapperSpec spec,
		string guard,
		string iface,
		string input
	)
	{
		string secure = spec.SecureName;
		string primitive = spec.Primitive;
		string contract = $"System.{iface}<{secure}>";
		// Bool lacks IParsable on .NET 7, and Guid lacks IUtf8SpanParsable before .NET 10.
		string source =
			spec.Kind == WrapperKind.Guid && iface == "IUtf8SpanParsable"
				? "System.Text.Encoding.UTF8.GetString(s)"
				: "s";
		string parse =
			spec.Kind == WrapperKind.Bool
				? "bool.Parse(s)"
				: $"PrimitiveParsing.Parse<{primitive}>({source}, provider)";
		string tryParse =
			spec.Kind == WrapperKind.Bool
				? "bool.TryParse(s, out bool plain)"
				: $"PrimitiveParsing.TryParse({source}, provider, out {primitive} plain)";
		sb.Append($"#if {guard}\n");
		sb.Append(Doc($"Parses input into its secured form (explicit {secure} parsing)."));
		sb.Append(Inline);
		sb.Append(
			$"\t\tstatic {secure} {contract}.Parse({input} s, IFormatProvider provider) =>\n"
		);
		sb.Append($"\t\t\tnew {secure}({parse});\n");
		sb.Append(Doc($"Tries to parse input into its secured form (explicit {secure} parsing)."));
		sb.Append(Inline);
		sb.Append(
			$"\t\tstatic bool {contract}.TryParse({input} s, IFormatProvider provider, out {secure} result)\n"
		);
		sb.Append("\t\t{\n");
		sb.Append($"\t\t\tif ({tryParse})\n");
		sb.Append("\t\t\t{\n");
		sb.Append($"\t\t\t\tresult = new {secure}(plain);\n");
		sb.Append("\t\t\t\treturn true;\n");
		sb.Append("\t\t\t}\n\n");
		sb.Append("\t\t\tresult = default;\n");
		sb.Append("\t\t\treturn false;\n");
		sb.Append("\t\t}\n");
		sb.Append("#endif\n");
	}

	/// <summary>Public IUtf8SpanFormattable.TryFormat, forwarded to the decrypted value.</summary>
	private static void EmitUtf8Format(StringBuilder sb)
	{
		sb.Append("#if NET8_0_OR_GREATER\n");
		sb.Append(Doc("Tries to format the decrypted value as UTF-8 bytes."));
		sb.Append(Inline);
		sb.Append(
			"\t\tpublic bool TryFormat(Span<byte> utf8Destination, out int bytesWritten, ReadOnlySpan<char> format, IFormatProvider provider) =>\n"
		);
		sb.Append(
			"\t\t\t((System.IUtf8SpanFormattable)Decrypted).TryFormat(utf8Destination, out bytesWritten, format, provider);\n"
		);
		sb.Append("#endif\n");
	}

	/// <summary>Rune UTF-8 forms via DecodeFromUtf8 (Rune has no string Parse surface).</summary>
	private static void EmitUtf8Rune(StringBuilder sb, string secure)
	{
		sb.Append("#if NET8_0_OR_GREATER\n");
		sb.Append(Doc($"Parses UTF-8 bytes holding exactly one rune into its secured form."));
		sb.Append(Inline);
		sb.Append(
			$"\t\tstatic {secure} System.IUtf8SpanParsable<{secure}>.Parse(ReadOnlySpan<byte> s, IFormatProvider provider)\n"
		);
		sb.Append("\t\t{\n");
		sb.Append(
			"\t\t\tif (System.Text.Rune.DecodeFromUtf8(s, out System.Text.Rune rune, out int consumed) == System.Buffers.OperationStatus.Done && consumed == s.Length)\n"
		);
		sb.Append("\t\t\t{\n");
		sb.Append($"\t\t\t\treturn new {secure}(rune);\n");
		sb.Append("\t\t\t}\n\n");
		sb.Append(
			"\t\t\tthrow new System.FormatException(\"The UTF-8 input does not contain exactly one encoded rune.\");\n"
		);
		sb.Append("\t\t}\n");
		sb.Append(
			Doc($"Tries to parse UTF-8 bytes holding exactly one rune into its secured form.")
		);
		sb.Append(Inline);
		sb.Append(
			$"\t\tstatic bool System.IUtf8SpanParsable<{secure}>.TryParse(ReadOnlySpan<byte> s, IFormatProvider provider, out {secure} result)\n"
		);
		sb.Append("\t\t{\n");
		sb.Append(
			"\t\t\tif (System.Text.Rune.DecodeFromUtf8(s, out System.Text.Rune rune, out int consumed) == System.Buffers.OperationStatus.Done && consumed == s.Length)\n"
		);
		sb.Append("\t\t\t{\n");
		sb.Append($"\t\t\t\tresult = new {secure}(rune);\n");
		sb.Append("\t\t\t\treturn true;\n");
		sb.Append("\t\t\t}\n\n");
		sb.Append("\t\t\tresult = default;\n");
		sb.Append("\t\t\treturn false;\n");
		sb.Append("\t\t}\n");
		sb.Append("#endif\n");
	}

	/// <summary>Allocation-light char enumeration over one decrypted snapshot (SecureString only).</summary>
	private static void EmitEnumerable(StringBuilder sb, string secure)
	{
		sb.Append(Doc("Returns an enumerator over the decrypted characters."));
		sb.Append(Inline);
		sb.Append(
			"\t\tpublic System.CharEnumerator GetEnumerator() => Decrypted.GetEnumerator();\n"
		);
		sb.Append(Doc("Returns an enumerator over the decrypted characters."));
		sb.Append(Inline);
		sb.Append(
			"\t\tSystem.Collections.Generic.IEnumerator<char> System.Collections.Generic.IEnumerable<char>.GetEnumerator() => GetEnumerator();\n"
		);
		sb.Append(Doc("Returns an enumerator over the decrypted characters."));
		sb.Append(Inline);
		sb.Append(
			"\t\tSystem.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();\n"
		);
	}
}
