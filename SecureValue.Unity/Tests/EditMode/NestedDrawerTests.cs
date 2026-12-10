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

			protected override void DrawControl(Rect position, GUIContent label, int value, Action<int> write)
			{
				displayed = value;
				write(value + 10);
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
