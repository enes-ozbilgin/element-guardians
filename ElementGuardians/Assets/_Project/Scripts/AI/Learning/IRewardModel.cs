namespace EG.AI.Learning
{
    /// The final boss's reward model (SPEC-v3 §6.1, plan §3.8): for a context (Features, version 1) one predicted
    /// reward per arm, in the boss brain's arm order. EG.ML runs the trained network behind it (T32); tests use a fake.
    public interface IRewardModel
    {
        void Predict(float[] context, float[] scores);
    }
}
