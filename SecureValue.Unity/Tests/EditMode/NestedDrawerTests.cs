#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace SecureValue.Unity.Tests
{
	public class NestedDrawerTests
	{
		[Serializable]
		public class Tier
		{
			public SecureInt level = 1;
		}

		[Serializable]
		public struct Slot
		{
			public SecureInt count;
		}

		public class Recipe : ScriptableObject
		{
			public SecureInt direct = 2;
			public Tier[] tiers = { new Tier(), new Tier { level = 3 } };
			public List<Slot> slots = new List<Slot> { new Slot { count = 4 } };
			public SecureInt[] values = { 5, 6 };
		}

		private class EditingDrawer : SecureIntDrawer
		{
			public int displayed;
			public bool mixed;

			protected override void DrawControl(Rect position, GUIContent label, int value, Action<int> write)
			{
				displayed = value;
				mixed = EditorGUI.showMixedValue;
				write(value + 10);
			}
		}

		[Test]
		public void DateTimeDrawerPreservesTheKindOfRoundTripInput()
		{
			var utc = new DateTime(2026, 11, 1, 5, 30, 0, DateTimeKind.Utc);
			foreach (var input in new[] { utc, utc.ToLocalTime(), DateTime.SpecifyKind(utc, DateTimeKind.Unspecified) })
			{
				Assert.True(SecureDateTimeDrawer.TryParseInput(input.ToString("O"), out var result));
				Assert.That(result.Kind, Is.EqualTo(input.Kind));
				SecureDateTime wrapped = result;
				Assert.That(wrapped.Decrypted.ToBinary(), Is.EqualTo(input.ToBinary()));
			}
		}

		[Test]
		public void MultiObjectEditUpdatesBothTiersAndUndoesTogether()
		{
			var first = ScriptableObject.CreateInstance<Recipe>();
			var second = ScriptableObject.CreateInstance<Recipe>();
			try
			{
				second.tiers[1].level = 8;
				using var serialized = new SerializedObject(new UnityEngine.Object[] { first, second });
				var property = serialized.FindProperty("tiers.Array.data[1].level");
				var drawer = new EditingDrawer();
				Undo.IncrementCurrentGroup();
				drawer.OnGUI(default, property, GUIContent.none);
				Assert.That(drawer.mixed, Is.True);
				Assert.That((int)first.tiers[1].level, Is.EqualTo(13));
				Assert.That((int)second.tiers[1].level, Is.EqualTo(13));
				Undo.FlushUndoRecordObjects();
				Undo.PerformUndo();
				Assert.That((int)first.tiers[1].level, Is.EqualTo(3));
				Assert.That((int)second.tiers[1].level, Is.EqualTo(8));
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(first);
				UnityEngine.Object.DestroyImmediate(second);
			}
		}

		[Test]
		public void InspectorEditUpdatesOnlyTheAddressedWrapper()
		{
			var recipe = ScriptableObject.CreateInstance<Recipe>();
			try
			{
				using var serialized = new SerializedObject(recipe);
				var drawer = new EditingDrawer();
				void Edit(string path, int expected)
				{
					serialized.Update();
					var property = serialized.FindProperty(path);
					Assert.That(property, Is.Not.Null, path);
					drawer.OnGUI(default, property, GUIContent.none);
					Assert.That(drawer.displayed, Is.EqualTo(expected), path);
				}

				Edit("direct", 2);
				Edit("tiers.Array.data[1].level", 3);
				Edit("slots.Array.data[0].count", 4);
				Edit("values.Array.data[1]", 6);
				Assert.That((int)recipe.direct, Is.EqualTo(12));
				Assert.That((int)recipe.tiers[0].level, Is.EqualTo(1));
				Assert.That((int)recipe.tiers[1].level, Is.EqualTo(13));
				Assert.That((int)recipe.slots[0].count, Is.EqualTo(14));
				Assert.That((int)recipe.values[0], Is.EqualTo(5));
				Assert.That((int)recipe.values[1], Is.EqualTo(16));
			}
			finally
			{
				UnityEngine.Object.DestroyImmediate(recipe);
			}
		}
	}
}
#endif
