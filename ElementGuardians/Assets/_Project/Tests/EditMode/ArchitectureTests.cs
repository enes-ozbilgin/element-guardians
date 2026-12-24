using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace EG.Tests
{
    /// T15 (plan §3.3): the sim knows no AI and no engine; the AI knows only the sim.
    public class ArchitectureTests
    {
        static string[] References(string assembly)
        {
            var a = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(x => x.GetName().Name == assembly);
            Assert.IsNotNull(a, assembly + " is loaded");
            return a.GetReferencedAssemblies().Select(r => r.Name).ToArray();
        }

        [TestCase("EG.Core", new string[0])]
        [TestCase("EG.AI", new[] { "EG.Core" })]
        [TestCase("EG.Data", new[] { "EG.Core" })]
        [TestCase("EG.ML", new[] { "EG.Core", "EG.AI" })]   // T32: the trained model behind EG.AI's IRewardModel
        public void OnlyTheAllowedGameAssembliesAreReferenced(string assembly, string[] allowed)
        {
            var game = References(assembly).Where(n => n.StartsWith("EG.")).ToArray();
            CollectionAssert.IsSubsetOf(game, allowed, assembly + " references " + string.Join(", ", game));
        }

        [TestCase("EG.Core")]
        [TestCase("EG.AI")]
        public void TheSimAndTheAiDoNotUseTheEngine(string assembly) =>
            Assert.IsFalse(References(assembly).Any(n => n.StartsWith("UnityEngine") || n.StartsWith("UnityEditor")), assembly);

        [Test] public void NoBrainsAreLeftInTheCore()
        {
            var core = Path.Combine(Application.dataPath, "_Project", "Scripts", "Core");
            Assert.IsFalse(Directory.Exists(Path.Combine(core, "Actors")));
            Assert.IsFalse(Directory.Exists(Path.Combine(core, "Learning")));
        }
    }
}
