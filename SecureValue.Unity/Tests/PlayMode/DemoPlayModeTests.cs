using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace SecureValue.Unity.Tests
{
	public class DemoPlayModeTests
	{
		private SecureValueDemo demo;

		private object Call(string name) =>
			typeof(SecureValueDemo)
				.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)
				.Invoke(demo, null);

		[SetUp]
		public void CreateDemo()
		{
			demo = new GameObject("SecureValue demo round trip").AddComponent<SecureValueDemo>();
		}

		[TearDown]
		public void DestroyDemo()
		{
			Object.Destroy(demo.gameObject);
		}

		[UnityTest]
		public IEnumerator SwappingSerializedValuesSurvivesFramesAndReset()
		{
			var randomState = Random.state;
			try
			{
				Call("Reset");
				var defaults = Call("Snapshot");
				var emptyJson = JsonUtility.ToJson(demo);
				Call("FillTestValues");
				var constants = Call("Snapshot");
				var knownJson = JsonUtility.ToJson(demo);
				Random.InitState(6101);
				Call("FillWithRandomValues");
				var random = Call("Snapshot");
				var randomJson = JsonUtility.ToJson(demo);
				Assert.AreNotEqual(constants, random);
				yield return null;
				Assert.AreEqual(random, Call("Snapshot"));
				JsonUtility.FromJsonOverwrite(knownJson, demo);
				Assert.AreEqual(constants, Call("Snapshot"));
				JsonUtility.FromJsonOverwrite(emptyJson, demo);
				Assert.AreEqual(defaults, Call("Snapshot"));
				JsonUtility.FromJsonOverwrite(randomJson, demo);
				yield return null;
				Assert.AreEqual(random, Call("Snapshot"));
				Call("Reset");
				Assert.AreEqual(defaults, Call("Snapshot"));
			}
			finally
			{
				Random.state = randomState;
			}
		}
	}
}
