using System.Linq;
using EG.AI;
using EG.Core;
using EG.ML;
using NUnit.Framework;

namespace EG.Tests
{
    /// The brains every test plays with (plan §3.3): registered once, as the server does on start, with the final
    /// boss's trained model (T32).
    [SetUpFixture]
    public class TestSetup
    {
        InferenceRewardModel _model;

        [OneTimeSetUp] public void RegisterBrains()
        {
            var c = EG.Data.ContentRegistry.Load().Build();
            _model = InferenceRewardModel.ForArms(BossBrain.ArmsOf(c, c.Bosses.Values.Single(b => b.Key == "boss.magma_titan")).arms);
            Brains.Factory = new AiFactory { Model = _model };
        }

        [OneTimeTearDown] public void Release() => _model?.Dispose();
    }
}
