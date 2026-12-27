using System.Collections.Generic;
using LibMMD.Model;
using LibMMD.Motion;
using UnityEngine;

namespace LibMMD.Unity3D
{
    internal sealed class UvMorphUpdater
    {
        private sealed class Target
        {
            public Mesh mesh;
            public List<int> mapping;
            public List<Vector4> buffer;
        }
        private readonly UvMorphEvaluator evaluator;
        private readonly List<Target> targets = new List<Target>();
        internal UvMorphUpdater(MmdModel model) { evaluator = new UvMorphEvaluator(model); }
        internal void Attach(Mesh mesh, List<int> mapping = null)
        {
            targets.Add(new Target { mesh = mesh, mapping = mapping,
                buffer = new List<Vector4>(mesh.vertexCount) });
        }
        internal void Update(MmdMotion motion, double time, bool force = false)
        {
            if (!evaluator.Evaluate(motion, time, force)) return;
            foreach (var target in targets)
                for (var channel = 0; channel < evaluator.Coordinates.Length; channel++)
                {
                    var values = evaluator.Coordinates[channel]; target.buffer.Clear();
                    if (target.mapping == null) target.buffer.AddRange(values);
                    else foreach (var index in target.mapping) target.buffer.Add(values[index]);
                    target.mesh.SetUVs(channel, target.buffer);
                }
        }
    }
}
