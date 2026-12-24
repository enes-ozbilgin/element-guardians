using System;
using UnityEngine;

namespace EG.ML
{
    /// What Tools/ml/train.py says about the model it wrote (model_card.json); only the fields the startup check reads.
    [Serializable]
    public sealed class ModelCard
    {
        [Serializable] public sealed class Arm { public int id; public string key; public bool counter; }

        public int featureVersion, inputDim, outputDim;
        public Arm[] arms;
        public string onnxSha256;

        public static ModelCard Parse(string json) => JsonUtility.FromJson<ModelCard>(json);
    }
}
