// Central wrapper inventory for SecureValue.CodeGen.
// One row per hand-written wrapper. The generator emits a sibling
// <c>SecureX.g.cs</c> partial (operators, conversions, interface boilerplate)
// next to each hand file.
namespace SecureValue.CodeGen;

/// <summary>Boilerplate category driving which emitters run for a wrapper.</summary>
internal enum WrapperKind
{
	/// <summary>8 integrals: full operator matrix, bitwise, shifts, conversions.</summary>
	Integral,

	/// <summary>float, double, decimal: arithmetic + comparison twins.</summary>
	Float,

	/// <summary>char: BCL char operator subset.</summary>
	Char,

	/// <summary>bool: equality + ordering only.</summary>
	Bool,

	/// <summary>string: concatenation + equality + ordering.</summary>
	String,

	/// <summary>DateTime, DateTimeOffset, TimeSpan, DateOnly, TimeOnly.</summary>
	DateTime,

	/// <summary>Guid.</summary>
	Guid,

	/// <summary>System.Text.Rune.</summary>
	Rune,

	/// <summary>BigInteger: full arithmetic, comparison-only twins.</summary>
	BigInteger,

	/// <summary>Complex: arithmetic on (C, double) pairs.</summary>
	Complex,

	/// <summary>System.Numerics vectors/matrices/quaternion/plane.</summary>
	Numerics,

	/// <summary>Unity engine value types (whole-file UNITY guarded).</summary>
	Unity,
}

/// <summary>One hand-written wrapper and where its generated partial lives.</summary>
internal sealed record WrapperSpec(
	string SecureName,
	string Primitive,
	string Namespace,
	string WrapperFolder,
	WrapperKind Kind
)
{
	/// <summary>File name of the generated partial, e.g. SecureInt.g.cs.</summary>
	public string GeneratedFileName => SecureName + ".g.cs";
}

internal static class Spec
{
	/// <summary>All 46 wrappers. Order is emission order (stable output).</summary>
	public static readonly WrapperSpec[] All =
	{
		// Core integrals.
		new("SecureSByte", "sbyte", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureByte", "byte", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureShort", "short", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureUShort", "ushort", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureInt", "int", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureUInt", "uint", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureLong", "long", "SecureValue", "Core", WrapperKind.Integral),
		new("SecureULong", "ulong", "SecureValue", "Core", WrapperKind.Integral),
		// Core floats.
		new("SecureFloat", "float", "SecureValue", "Core", WrapperKind.Float),
		new("SecureDouble", "double", "SecureValue", "Core", WrapperKind.Float),
		new("SecureDecimal", "decimal", "SecureValue", "Core", WrapperKind.Float),
		// Core misc primitives.
		new("SecureChar", "char", "SecureValue", "Core", WrapperKind.Char),
		new("SecureBool", "bool", "SecureValue", "Core", WrapperKind.Bool),
		new("SecureString", "string", "SecureValue", "Core", WrapperKind.String),
		// Core dates / times.
		new("SecureDateTime", "DateTime", "SecureValue", "Core", WrapperKind.DateTime),
		new(
			"SecureDateTimeOffset",
			"DateTimeOffset",
			"SecureValue",
			"Core",
			WrapperKind.DateTime
		),
		new("SecureDateOnly", "DateOnly", "SecureValue", "Core", WrapperKind.DateTime),
		new("SecureTimeOnly", "TimeOnly", "SecureValue", "Core", WrapperKind.DateTime),
		new("SecureTimeSpan", "TimeSpan", "SecureValue", "Core", WrapperKind.DateTime),
		// Core misc structs.
		new("SecureGuid", "Guid", "SecureValue", "Core", WrapperKind.Guid),
		new("SecureRune", "Rune", "SecureValue", "Core", WrapperKind.Rune),
		// Numerics (namespace SecureValue.Numerics).
		new(
			"SecureBigInteger",
			"BigInteger",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.BigInteger
		),
		new(
			"SecureComplex",
			"Complex",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Complex
		),
		new(
			"SecureMatrix3x2",
			"Matrix3x2",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		new(
			"SecureMatrix4x4",
			"Matrix4x4",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		new(
			"SecurePlane",
			"Plane",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		new(
			"SecureQuaternion",
			"Quaternion",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		new(
			"SecureVector2",
			"Vector2",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		new(
			"SecureVector3",
			"Vector3",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		new(
			"SecureVector4",
			"Vector4",
			"SecureValue.Numerics",
			"Numerics",
			WrapperKind.Numerics
		),
		// Unity engine types (namespace SecureValue.Unity).
		new("SecureVector2", "Vector2", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new(
			"SecureVector2Int",
			"Vector2Int",
			"SecureValue.Unity",
			"Unity",
			WrapperKind.Unity
		),
		new("SecureVector3", "Vector3", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new(
			"SecureVector3Int",
			"Vector3Int",
			"SecureValue.Unity",
			"Unity",
			WrapperKind.Unity
		),
		new("SecureVector4", "Vector4", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new("SecureRect", "Rect", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new("SecureRectInt", "RectInt", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new("SecureBounds", "Bounds", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new(
			"SecureBoundsInt",
			"BoundsInt",
			"SecureValue.Unity",
			"Unity",
			WrapperKind.Unity
		),
		new("SecureColor", "Color", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new("SecureColor32", "Color32", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new(
			"SecureQuaternion",
			"Quaternion",
			"SecureValue.Unity",
			"Unity",
			WrapperKind.Unity
		),
		new(
			"SecureMatrix4x4",
			"Matrix4x4",
			"SecureValue.Unity",
			"Unity",
			WrapperKind.Unity
		),
		new("SecurePlane", "Plane", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new("SecureRay", "Ray", "SecureValue.Unity", "Unity", WrapperKind.Unity),
		new(
			"SecureLayerMask",
			"LayerMask",
			"SecureValue.Unity",
			"Unity",
			WrapperKind.Unity
		),
	};
}
