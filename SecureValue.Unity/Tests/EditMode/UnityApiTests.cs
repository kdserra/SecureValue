#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using SecureValue;

namespace SecureValue.Unity.Tests
{
	/// <summary>
	/// EditMode coverage for Unity-family API the WrapperTests mirror does not
	/// pin: mixed plain twins (P,T)/(T,P), forward-only scalar twins, the
	/// Quaternion/Matrix4x4 products, unary minus, happy-path ToString/Equals/
	/// GetHashCode/interface dispatch, tampered save-data, and PropertyDrawer
	/// wiring (one drawer per wrapper — reflection only, no IMGUI involved).
	/// Fully-qualified wrapper names throughout (Unity/Numerics families share
	/// simple names). Anything here that fails in the sandbox is a real bug:
	/// every type/member below was verified against the staged sources.
	/// </summary>
	public class UnityApiTests
	{
		[TestCase("\n")]
		[TestCase("\r\n")]
		public void DemoReadsPreviousResetExportWithoutRewritingIt(string newline)
		{
			string json =
				"{\n  \"entries\": [\n    { \"name\": \"playerRankInitial\", \"value\": \"\0\" }\n  ]\n}\n".Replace(
					"\n",
					newline
				);
			var parse = typeof(SecureValueDemo).GetMethod(
				"Parse",
				BindingFlags.Static | BindingFlags.NonPublic
			);
			var entries = (List<(string, string)>)parse.Invoke(null, new object[] { json });
			Assert.AreEqual(("playerRankInitial", "\0"), entries[0]);
			var error = Assert.Throws<TargetInvocationException>(() =>
				parse.Invoke(null, new object[] { json + "junk" })
			);
			Assert.IsInstanceOf<FormatException>(error.InnerException);
		}

		[Test]
		public void FailedLoadLeavesUnityValueIntact()
		{
			CheckFailedLoad(
				new SecureRay(new Ray(Vector3.one, Vector3.right)),
				new SecureRay(new Ray(Vector3.zero, Vector3.up)),
				16,
				6
			);
			CheckFailedLoad(
				new SecureBoundsInt(new BoundsInt(1, 2, 3, 4, 5, 6)),
				new SecureBoundsInt(new BoundsInt(7, 8, 9, 10, 11, 12)),
				16,
				6
			);
			CheckFailedLoad(
				new SecureMatrix4x4(Matrix4x4.identity),
				new SecureMatrix4x4(Matrix4x4.zero),
				48,
				8
			);
		}

		private static void CheckFailedLoad<T>(T original, T incoming, int offset, int stride)
			where T : struct, ISecureSerialization
		{
			var packed = incoming.SaveToSerialized();
			packed[offset + 2] ^= 1;
			packed[offset + stride + 2] ^= 1;
			ISecureSerialization target = original;
			Assert.Throws<TamperedException>(() => target.LoadFromSerialized(packed));
			Assert.AreEqual(original, (T)target);
		}

		[Test]
		public void DemoJsonPreservesEscapesAndAllUtf16CodeUnits()
		{
			const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
			var escape = typeof(SecureValueDemo).GetMethod("Escape", flags);
			var parse = typeof(SecureValueDemo).GetMethod("Parse", flags);
			string raw = "C:\\new\\test\\raw\\\"quoted\"\0\b\f\n\r\t\u001F\uD800X\uDC00🌐";
			string encoded = (string)escape.Invoke(null, new object[] { raw });
			foreach (char c in encoded)
				Assert.IsFalse(char.IsControl(c) || char.IsSurrogate(c));
			string document =
				"{\"entries\":[{\"value\":\"" + encoded + "\",\"name\":\"playerName\"}]}";
			var entries = (List<(string, string)>)parse.Invoke(null, new object[] { document });
			Assert.AreEqual(("playerName", raw), entries[0]);
		}

		[TestCase("{\"entries\":[{\"name\":\"x\",\"value\":\"1\"}")]
		[TestCase("{\"entries\":[]} garbage")]
		[TestCase(
			"{\"entries\":[{\"name\":\"x\",\"value\":\"1\"},{\"name\":\"x\",\"value\":\"1\"}]}"
		)]
		[TestCase("{\"entries\":[{\"name\":\"x\",\"value\":\"\\q\"}]}")]
		[TestCase("{\"entries\":[{\"name\":\"x\",\"value\":\"\\uZZZZ\"}]}")]
		[TestCase("{\"entries\":[{\"name\":\"x\",\"value\":\"1\",\"value\":\"2\"}]}")]
		[TestCase("{\"entries\":[{\"name\":\"x\",\"value\":\"raw\nnewline\"}]}")]
		public void DemoRejectsMalformedSnapshots(string json)
		{
			var parse = typeof(SecureValueDemo).GetMethod(
				"Parse",
				BindingFlags.Static | BindingFlags.NonPublic
			);
			var error = Assert.Throws<TargetInvocationException>(() =>
				parse.Invoke(null, new object[] { json })
			);
			Assert.IsInstanceOf<FormatException>(error.InnerException);
		}

		private sealed class DecimalDrawerProbe : SecureDecimalDrawer
		{
			public bool DisplaysMatch(decimal first, decimal other) => SameDisplay(first, other);
		}

		[Test]
		public void AddingAndResettingDemoRestoresUnsetPlayerName()
		{
			var gameObject = new GameObject();
			try
			{
				var demo = gameObject.AddComponent<SecureValueDemo>();
				const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic;
				var nameField = typeof(SecureValueDemo).GetField("playerName", fields);
				var lastField = typeof(SecureValueDemo).GetField("puzzleSolutionNumber", fields);
				Assert.IsFalse(
					((SecureValue.Numerics.SecureBigInteger)lastField.GetValue(demo)).IsUnset
				);
				nameField.SetValue(demo, (SecureString)"Player");
				typeof(SecureValueDemo).GetMethod("Reset", fields).Invoke(demo, null);
				Assert.IsTrue(((SecureString)nameField.GetValue(demo)).IsUnset);
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(gameObject);
			}
		}

		[Test]
		public void DecimalMixedValuesFollowDisplayedPrecision()
		{
			var drawer = new DecimalDrawerProbe();
			Assert.IsFalse(drawer.DisplaysMatch(1.0m, 1.00m));
			Assert.IsTrue(drawer.DisplaysMatch(1.00m, 1.00m));
			Assert.IsFalse(drawer.DisplaysMatch(1.00m, 2.00m));
		}

		[Test]
		public void Vector3OperatorsUseUnityToleranceWithEitherOperandWrapped()
		{
			var near = new Vector3(0.000001f, 0, 0);
			SecureValue.Unity.SecureVector3 a = Vector3.zero;
			SecureValue.Unity.SecureVector3 b = near;
			Assert.IsTrue(a == b);
			Assert.IsFalse(a != b);
			Assert.AreEqual(a == b, a == near);
			Assert.AreEqual(a == b, Vector3.zero == b);
			Assert.IsFalse(a.Equals(b));
			Assert.AreEqual(2, new HashSet<SecureValue.Unity.SecureVector3> { a, b }.Count);
		}

		[Test]
		public void WrappedOperatorsFollowUnityToleranceForNearValues()
		{
			const float delta = 0.000001f;
			SecureVector2 v2 = Vector2.zero;
			SecureVector2 nearV2 = new Vector2(delta, 0);
			SecureVector4 v4 = Vector4.zero;
			SecureVector4 nearV4 = new Vector4(delta, 0, 0, 0);
			SecureQuaternion rotation = Quaternion.identity;
			SecureQuaternion nearRotation = new Quaternion(delta, 0, 0, 1);
			SecureColor color = Color.black;
			SecureColor nearColor = new Color(delta, 0, 0, 1);
			SecureMatrix4x4 matrix = Matrix4x4.identity;
			var changed = Matrix4x4.identity;
			changed.m01 = delta;
			SecureMatrix4x4 nearMatrix = changed;
			SecureBounds bounds = new Bounds(Vector3.zero, Vector3.one);
			SecureBounds nearBounds = new Bounds(new Vector3(delta, 0, 0), Vector3.one);
			SecurePlane plane = new Plane(Vector3.up, 0);
			SecurePlane nearPlane = new Plane(new Vector3(delta, 1, 0), 0);

			Assert.IsTrue(v2 == nearV2 && !(v2 != nearV2));
			Assert.IsTrue(v4 == nearV4 && !(v4 != nearV4));
			Assert.IsTrue(rotation == nearRotation && !(rotation != nearRotation));
			Assert.IsTrue(color == nearColor && !(color != nearColor));
			Assert.IsTrue(matrix == nearMatrix && !(matrix != nearMatrix));
			Assert.IsTrue(bounds == nearBounds && !(bounds != nearBounds));
			Assert.IsTrue(plane == nearPlane && !(plane != nearPlane));
		}

		[Test]
		public void UnityHashKeysWithDifferentNaNPayloadsCompareEqual()
		{
			float a = float.NaN;
			float b = BitConverter.Int32BitsToSingle(0x7fc00001);
			var first = new Vector3(0, a, 2);
			var second = new Vector3(0, b, 2);
			AssertHashLookup<SecureVector2>(new Vector2(a, 1), new Vector2(b, 1));
			AssertHashLookup<SecureVector3>(first, second);
			AssertHashLookup<SecureVector4>(new Vector4(0, 1, 2, a), new Vector4(0, 1, 2, b));
			var m = Matrix4x4.identity;
			m.m32 = a;
			var n = m;
			n.m32 = b;
			AssertHashLookup<SecureMatrix4x4>(m, n);
			AssertHashLookup<SecureBounds>(
				new Bounds(first, Vector3.one),
				new Bounds(second, Vector3.one)
			);
			AssertHashLookup<SecureRay>(new Ray(first, Vector3.up), new Ray(second, Vector3.up));
		}

		private static void AssertHashLookup<T>(T first, T second)
		{
			var keys = new HashSet<T> { first };
			Assert.IsTrue(keys.Contains(first), typeof(T).Name);
			Assert.IsTrue(keys.Contains(second), typeof(T).Name);
		}

		[Test]
		public void RectOperatorsFollowNativeNaNSemantics()
		{
			var plain = new Rect(float.NaN, 0, 1, 1);
			SecureRect first = plain;
			SecureRect second = plain;
			Assert.IsFalse(first == second);
			Assert.IsTrue(first != second);
			Assert.AreEqual(first == second, first == plain);
			Assert.AreEqual(first != second, plain != second);
			Assert.IsTrue(first.Equals(second));
		}

		[TestCase(false, 2, 3)]
		[TestCase(true, 1, 2)]
		public void ComponentDrawerHeightIncludesNarrowLabel(
			bool wide,
			int vectorLines,
			int boundsLines
		)
		{
			bool previous = EditorGUIUtility.wideMode;
			try
			{
				EditorGUIUtility.wideMode = wide;
				float line = EditorGUIUtility.singleLineHeight;
				float gap = EditorGUIUtility.standardVerticalSpacing;
				Assert.AreEqual(
					vectorLines * line + (vectorLines - 1) * gap,
					new SecureVector3UnityDrawer().GetPropertyHeight(null, GUIContent.none)
				);
				Assert.AreEqual(
					boundsLines * line + (boundsLines - 1) * gap,
					new SecureBoundsUnityDrawer().GetPropertyHeight(null, GUIContent.none)
				);
			}
			finally
			{
				EditorGUIUtility.wideMode = previous;
			}
		}

#if UNITY_2021_2_OR_NEWER
		[Test]
		public void AdditionalBuildTargetsReceiveThePackageSymbol()
		{
			foreach (
				var target in new[]
				{
					UnityEditor.Build.NamedBuildTarget.Server,
					UnityEditor.Build.NamedBuildTarget.tvOS,
					UnityEditor.Build.NamedBuildTarget.PS4,
					UnityEditor.Build.NamedBuildTarget.NintendoSwitch,
				}
			)
			{
				CollectionAssert.Contains(
					PlayerSettings.GetScriptingDefineSymbols(target).Split(';'),
					"SECUREVALUE",
					target.TargetName
				);
			}
		}
#endif

		[Test]
		public void PlaneAndRectIntMixedComparisonsAgreeInBothDirections()
		{
			var plane = new Plane(Vector3.up, 1);
			SecurePlane near = new Plane(new Vector3(0.000001f, 1, 0), 1);
			Assert.IsTrue(near == plane && plane == near);
			plane.distance = 2;
			Assert.IsTrue(near != plane && plane != near);

			var rect = new RectInt(2, 3, 4, 5);
			SecureRectInt wrapped = rect;
			Assert.IsTrue(wrapped == rect && rect == wrapped);
			rect.width++;
			Assert.IsTrue(wrapped != rect && rect != wrapped);
		}

		[Test]
		public void NumericsVectorContainingNaNCanBeFoundInHashSet()
		{
			var value = new System.Numerics.Vector3(1, float.NaN, 3);
			SecureValue.Numerics.SecureVector3 first = value;
			SecureValue.Numerics.SecureVector3 second = value;
			Assert.IsTrue(
				new HashSet<SecureValue.Numerics.SecureVector3> { first }.Contains(second)
			);
			Assert.IsFalse(first == second);
			Assert.IsTrue(first != second);
		}

		[Test]
		public void MixedTwins_BindBothOrders()
		{
			SecureValue.Unity.SecureVector2 sv2 = new Vector2(1f, 2f);
			Vector2 plain2 = new Vector2(4f, 6f);
			Assert.AreEqual(new Vector2(5f, 8f), (Vector2)(sv2 + plain2));
			Assert.AreEqual(new Vector2(5f, 8f), (Vector2)(plain2 + sv2));
			Assert.AreEqual(new Vector2(-3f, -4f), (Vector2)(sv2 - plain2));
			Assert.AreEqual(new Vector2(3f, 4f), (Vector2)(plain2 - sv2));
			Assert.True(sv2 == new Vector2(1f, 2f));
			Assert.True(new Vector2(1f, 2f) == sv2);

			SecureValue.Unity.SecureVector3Int sv3i = new Vector3Int(1, 2, 3);
			Vector3Int plain3i = new Vector3Int(4, 5, 6);
			Assert.AreEqual(new Vector3Int(5, 7, 9), (Vector3Int)(sv3i + plain3i));
			Assert.AreEqual(new Vector3Int(5, 7, 9), (Vector3Int)(plain3i + sv3i));

			SecureValue.Unity.SecureColor sc = new Color(0.25f, 0.5f, 0.125f, 1f);
			Color plainC = new Color(0.5f, 0.25f, 0.625f, 0f);
			Assert.AreEqual(new Color(0.75f, 0.75f, 0.75f, 1f), (Color)(sc + plainC));
			Assert.AreEqual(new Color(0.75f, 0.75f, 0.75f, 1f), (Color)(plainC + sc));

			SecureValue.Unity.SecureRect sr = new Rect(1f, 2f, 3f, 4f);
			Rect plainR = new Rect(1f, 2f, 3f, 4f);
			Assert.True(sr == plainR);
			Assert.True(plainR == sr);
		}

		[Test]
		public void ScalarTwins_ForwardOnly()
		{
			SecureValue.Unity.SecureVector2 v2 = new Vector2(1f, 2f);
			Assert.AreEqual(new Vector2(1f, 2f) * 2f, (Vector2)(v2 * 2f));
			Assert.AreEqual(new Vector2(1f, 2f) / 2f, (Vector2)(v2 / 2f));

			SecureValue.Unity.SecureVector2Int v2i = new Vector2Int(1, 2);
			Assert.AreEqual(new Vector2Int(1, 2) * 2, (Vector2Int)(v2i * 2));
			Assert.AreEqual(new Vector2Int(1, 2) / 2, (Vector2Int)(v2i / 2));

			SecureValue.Unity.SecureColor c = new Color(0.25f, 0.5f, 0.125f, 1f);
			Assert.AreEqual(new Color(0.25f, 0.5f, 0.125f, 1f) * 0.5f, (Color)(c * 0.5f));
		}

		[Test]
		public void Products_QuaternionAndMatrix()
		{
			Quaternion r = Quaternion.Euler(10f, 20f, 30f);
			SecureValue.Unity.SecureQuaternion a = r;
			SecureValue.Unity.SecureQuaternion b = r;
			Assert.AreEqual(r * r, (Quaternion)(a * b));
			Assert.AreEqual(r * r, (Quaternion)(a * r));
			Assert.AreEqual(r * r, (Quaternion)(r * a));

			Matrix4x4 m = Matrix4x4.TRS(
				new Vector3(1f, 2f, 3f),
				Quaternion.identity,
				new Vector3(2f, 2f, 2f)
			);
			SecureValue.Unity.SecureMatrix4x4 ma = m;
			SecureValue.Unity.SecureMatrix4x4 mb = m;
			Assert.AreEqual(m * m, (Matrix4x4)(ma * mb));
			Assert.AreEqual(m * m, (Matrix4x4)(ma * m));
			Assert.AreEqual(m * m, (Matrix4x4)(m * ma));
		}

		[Test]
		public void UnaryMinus_Vectors()
		{
			Assert.AreEqual(
				-new Vector2(1f, -2f),
				(Vector2)(-(SecureValue.Unity.SecureVector2)new Vector2(1f, -2f))
			);
			Assert.AreEqual(
				-new Vector3(1f, -2f, 3f),
				(Vector3)(-(SecureValue.Unity.SecureVector3)new Vector3(1f, -2f, 3f))
			);
			Assert.AreEqual(
				-new Vector4(1f, -2f, 3f, -4f),
				(Vector4)(-(SecureValue.Unity.SecureVector4)new Vector4(1f, -2f, 3f, -4f))
			);
		}

		[Test]
		public void Members_HappyPath()
		{
			SecureValue.Unity.SecureVector3 v3 = new Vector3(1f, 2f, 3f);
			Assert.AreEqual(new Vector3(1f, 2f, 3f).ToString(), v3.ToString());
			Assert.AreEqual(new Vector3(1f, 2f, 3f).GetHashCode(), v3.GetHashCode());
			// Equals(object) is narrow library-wide (SecureX only, all 46
			// wrappers): plain-type equality goes through ==/!= and
			// IEquatable<TPlain>, pinned below.
			Assert.False(v3.Equals((object)new Vector3(1f, 2f, 3f)));
			Assert.False(v3.Equals((object)new Vector3(0f, 0f, 0f)));
			Assert.False(v3.Equals((object)"not a vector"));
			Assert.True(((IEquatable<SecureValue.Unity.SecureVector3>)v3).Equals(v3));
			Assert.True(((IEquatable<Vector3>)v3).Equals(new Vector3(1f, 2f, 3f)));

			SecureValue.Unity.SecureColor c = new Color(0.1f, 0.2f, 0.3f, 1f);
			Assert.AreEqual(new Color(0.1f, 0.2f, 0.3f, 1f).ToString(), c.ToString());

			SecureValue.Unity.SecureRay ray = new Ray(
				new Vector3(1f, 2f, 3f),
				new Vector3(0f, 0f, 1f)
			);
			Assert.AreEqual(
				new Ray(new Vector3(1f, 2f, 3f), new Vector3(0f, 0f, 1f)).GetHashCode(),
				ray.GetHashCode()
			);
		}

		[Test]
		public void TamperedSaveData_ThrowsOnDeserialize()
		{
			TamperSerializedCheck(
				(SecureValue.Unity.SecureVector3)new Vector3(1f, 2f, 3f),
				w => (object)(Vector3)w
			);
			TamperSerializedCheck(
				(SecureValue.Unity.SecureColor32)new Color32(1, 2, 3, 4),
				w => (object)(Color32)w
			);
			TamperSerializedCheck(
				(SecureValue.Unity.SecureBounds)
					new Bounds(new Vector3(1f, 2f, 3f), new Vector3(4f, 5f, 6f)),
				w => (object)(Bounds)w
			);
			TamperSerializedCheck(
				(SecureValue.Unity.SecureRay)
					new Ray(new Vector3(1f, 2f, 3f), new Vector3(0f, 0f, 1f)),
				w => (object)(Ray)w
			);
			TamperSerializedCheck(
				(SecureValue.Unity.SecureLayerMask)new LayerMask() { value = 5 },
				w => (object)((LayerMask)w).value
			);
			TamperSerializedCheck(
				(SecureValue.Unity.SecureMatrix4x4)Matrix4x4.identity,
				w => (object)(Matrix4x4)w
			);
		}

		[Test]
		public void Drawers_ExactlyOnePerWrapper()
		{
			// Every Unity-compilable wrapper (18 Core + 9 Numerics + 16 Unity)
			// must have exactly one PropertyDrawer targeting it. Reflection
			// only — no IMGUI involved, so this runs headless in EditMode.
			// Catches dead/duplicate/mistargeted drawers (the session-20 class).
			string[] expected =
			{
				"SecureValue.SecureBool",
				"SecureValue.SecureByte",
				"SecureValue.SecureChar",
				"SecureValue.SecureDateTime",
				"SecureValue.SecureDateTimeOffset",
				"SecureValue.SecureDecimal",
				"SecureValue.SecureDouble",
				"SecureValue.SecureFloat",
				"SecureValue.SecureGuid",
				"SecureValue.SecureInt",
				"SecureValue.SecureLong",
				"SecureValue.SecureSByte",
				"SecureValue.SecureShort",
				"SecureValue.SecureString",
				"SecureValue.SecureTimeSpan",
				"SecureValue.SecureUInt",
				"SecureValue.SecureULong",
				"SecureValue.SecureUShort",
				"SecureValue.Numerics.SecureBigInteger",
				"SecureValue.Numerics.SecureComplex",
				"SecureValue.Numerics.SecureMatrix3x2",
				"SecureValue.Numerics.SecureMatrix4x4",
				"SecureValue.Numerics.SecurePlane",
				"SecureValue.Numerics.SecureQuaternion",
				"SecureValue.Numerics.SecureVector2",
				"SecureValue.Numerics.SecureVector3",
				"SecureValue.Numerics.SecureVector4",
				"SecureValue.Unity.SecureBounds",
				"SecureValue.Unity.SecureBoundsInt",
				"SecureValue.Unity.SecureColor",
				"SecureValue.Unity.SecureColor32",
				"SecureValue.Unity.SecureLayerMask",
				"SecureValue.Unity.SecureMatrix4x4",
				"SecureValue.Unity.SecurePlane",
				"SecureValue.Unity.SecureQuaternion",
				"SecureValue.Unity.SecureRay",
				"SecureValue.Unity.SecureRect",
				"SecureValue.Unity.SecureRectInt",
				"SecureValue.Unity.SecureVector2",
				"SecureValue.Unity.SecureVector2Int",
				"SecureValue.Unity.SecureVector3",
				"SecureValue.Unity.SecureVector3Int",
				"SecureValue.Unity.SecureVector4",
			};
			Array.Sort(expected);

			FieldInfo targetField = typeof(CustomPropertyDrawer).GetField(
				"m_Type",
				BindingFlags.NonPublic | BindingFlags.Instance
			);
			Assert.NotNull(targetField, "CustomPropertyDrawer.m_Type missing");

			Assembly runtime = typeof(SecureValue.Unity.SecureVector3).Assembly;
			List<string> actual = new List<string>();
			foreach (Type t in runtime.GetTypes())
			{
				object[] attrs = t.GetCustomAttributes(typeof(CustomPropertyDrawer), false);
				foreach (object attr in attrs)
				{
					Type target = (Type)targetField.GetValue(attr);
					actual.Add(target.FullName ?? target.Name);
				}
			}
			actual.Sort();
			Assert.AreEqual(string.Join(";", expected), string.Join(";", actual));
		}

		private static void TamperSerializedCheck<TWrapper>(
			TWrapper wrapper,
			Func<TWrapper, object> read
		)
		{
			// Save through the genuine callback, flip every serialized word
			// (both backup copies die, so the reload throws), and confirm the
			// tamper surfaces instead of decrypting.
			object box = wrapper;
			((ISerializationCallbackReceiver)box).OnBeforeSerialize();
			FieldInfo field = box.GetType()
				.GetField("_serialized", BindingFlags.NonPublic | BindingFlags.Instance);
			Assert.NotNull(field);
			uint[] words = (uint[])field.GetValue(box);
			Assert.NotNull(words);
			for (int i = 0; i < words.Length; i++)
			{
				words[i] ^= 0xFFFFFFFFU;
			}
			Assert.Throws<TamperedException>(() =>
			{
				((ISerializationCallbackReceiver)box).OnAfterDeserialize();
				read((TWrapper)box);
			});
		}
	}
}
#endif
