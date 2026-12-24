using System;
using EG.Core;

namespace EG.AI.Learning
{
    /// Disjoint LinUCB (SPEC-v2 §4.1): per arm, score = θᵀx + α·√(xᵀA⁻¹x) with θ = A⁻¹b.
    /// A⁻¹ is kept directly and updated with Sherman–Morrison, so no matrix is ever inverted.
    /// Deterministic: ties are broken by the seeded RNG, which is only drawn on a tie.
    public sealed class LinUcb
    {
        public readonly int Arms, Dim;
        public float Alpha;
        readonly double[][] _aInv, _b;   // per arm: Dim×Dim row-major, Dim
        readonly Random _rng;

        public LinUcb(int arms, int dim, float alpha, int seed)
        {
            Arms = arms; Dim = dim; Alpha = alpha; _rng = new Random(seed);
            _aInv = new double[arms][]; _b = new double[arms][];
            for (int a = 0; a < arms; a++)
            {
                _aInv[a] = new double[dim * dim]; _b[a] = new double[dim];
                for (int i = 0; i < dim; i++) _aInv[a][i * dim + i] = 1.0;   // A = I
            }
        }

        public double Score(int arm, float[] x)
        {
            double[] m = _aInv[arm], b = _b[arm];
            double mean = 0, var = 0;
            for (int i = 0; i < Dim; i++)
            {
                double row = 0;   // (A⁻¹x)_i
                for (int j = 0; j < Dim; j++) row += m[i * Dim + j] * x[j];
                mean += row * b[i];   // θᵀx = (A⁻¹b)ᵀx = bᵀ(A⁻¹x), A⁻¹ symmetric
                var += row * x[i];
            }
            return mean + Alpha * Math.Sqrt(Math.Max(0, var));
        }

        public double[] Scores(float[] x)
        {
            var s = new double[Arms];
            for (int a = 0; a < Arms; a++) s[a] = Score(a, x);
            return s;
        }

        /// The highest-scoring allowed arm, or -1 when `allowed` rules out every arm.
        public int Choose(float[] x, bool[] allowed = null)
        {
            int best = -1, ties = 0; double top = double.NegativeInfinity;
            for (int a = 0; a < Arms; a++)
            {
                if (allowed != null && !allowed[a]) continue;
                double s = Score(a, x);
                if (s > top + 1e-12) { best = a; top = s; ties = 1; }
                else if (s >= top - 1e-12 && _rng.Next(++ties) == 0) best = a;   // uniform among ties (reservoir)
            }
            return best;
        }

        /// A += xxᵀ, b += r·x.
        public void Update(int arm, float[] x, float reward)
        {
            double[] m = _aInv[arm], b = _b[arm];
            var u = new double[Dim];   // A⁻¹x
            double denom = 1;
            for (int i = 0; i < Dim; i++)
            {
                for (int j = 0; j < Dim; j++) u[i] += m[i * Dim + j] * x[j];
                denom += x[i] * u[i];
            }
            for (int i = 0; i < Dim; i++)
            {
                for (int j = 0; j < Dim; j++) m[i * Dim + j] -= u[i] * u[j] / denom;
                b[i] += reward * x[i];
            }
        }

        /// One arm's learning (A⁻¹ row-major, b), copied out.
        public (double[] aInv, double[] b) GetArm(int arm) => ((double[])_aInv[arm].Clone(), (double[])_b[arm].Clone());

        /// Puts one arm's learning back; ignored when the sizes do not match this bandit.
        public void SetArm(int arm, double[] aInv, double[] b)
        {
            if (aInv == null || b == null || aInv.Length != Dim * Dim || b.Length != Dim) return;
            Array.Copy(aInv, _aInv[arm], aInv.Length); Array.Copy(b, _b[arm], b.Length);
        }

        /// Learning state for the campaign save (flat arrays so JsonUtility can write it).
        [Serializable] public sealed class State { public int arms, dim; public double[] aInv, b; }

        public State Save()
        {
            var s = new State { arms = Arms, dim = Dim, aInv = new double[Arms * Dim * Dim], b = new double[Arms * Dim] };
            for (int a = 0; a < Arms; a++)
            {
                Array.Copy(_aInv[a], 0, s.aInv, a * Dim * Dim, Dim * Dim);
                Array.Copy(_b[a], 0, s.b, a * Dim, Dim);
            }
            return s;
        }

        public void Load(State s)
        {
            if (s.arms != Arms || s.dim != Dim) throw new ArgumentException($"state is {s.arms}×{s.dim}, bandit is {Arms}×{Dim}");
            for (int a = 0; a < Arms; a++)
            {
                Array.Copy(s.aInv, a * Dim * Dim, _aInv[a], 0, Dim * Dim);
                Array.Copy(s.b, a * Dim, _b[a], 0, Dim);
            }
        }
    }
}
