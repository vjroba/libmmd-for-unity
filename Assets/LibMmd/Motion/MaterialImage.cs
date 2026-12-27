using System;
using System.Collections.Generic;
using LibMMD.Model;
using UnityEngine;

namespace LibMMD.Motion
{
    // Evaluated at the displayed time, independently of the physics worker's poser.
    // Evaluates surface values and texture multiply/add coefficients together.
    public class MaterialMorphEvaluator
    {
        private readonly MmdModel _model;
        private readonly Morph[] _morphs;
        private readonly MaterialImage[] _multiply;
        private readonly MaterialImage[] _add;
        private readonly bool[] _visiting;
        private readonly float[] _weights;
        private MmdMotion _previousMotion;
        private bool _evaluated;
        public bool[] Affected { get; private set; }
        public Vector2[] Alpha { get; private set; }
        public bool HasAffectedMaterials { get; private set; }
        public MaterialImage[] Values { get; private set; }
        public MaterialImage[] Multipliers { get { return _multiply; } }
        public MaterialImage[] Additions { get { return _add; } }
        public bool[] MaterialAffected { get; private set; }
        public bool HasMaterialMorphs { get; private set; }

        public MaterialMorphEvaluator(MmdModel model)
        {
            _model = model;
            _morphs = model.Morphs ?? new Morph[0];
            var count = model.Parts.Length;
            _multiply = new MaterialImage[count];
            _add = new MaterialImage[count];
            Values = new MaterialImage[count]; MaterialAffected = new bool[count];
            for (var i = 0; i < count; i++) { _multiply[i] = new MaterialImage(1); _add[i] = new MaterialImage(0); Values[i] = new MaterialImage(0); }
            Alpha = new Vector2[count];
            Affected = new bool[count];
            _visiting = new bool[_morphs.Length];
            _weights = new float[_morphs.Length];
            foreach (var morph in _morphs)
            {
                if (morph.Type != Morph.MorphType.MorphTypeMaterial) continue;
                foreach (Morph.MaterialMorph data in morph.MorphDatas)
                {
                    var neutral = data.Method == Morph.MaterialMorph.MaterialMorphMethod.MorphMatMul ? 1f : 0f;
                    for (var i = 0; i < count; i++)
                        if (data.Global || data.MaterialIndex == -1 || data.MaterialIndex == i)
                        {
                            MaterialAffected[i] = true; HasMaterialMorphs = true;
                            if (data.Diffuse.a != neutral || data.EdgeColor.a != neutral)
                            { Affected[i] = true; HasAffectedMaterials = true; }
                        }
                }
            }
            Evaluate(null, 0);
        }

        // Materials whose opacity the motion can actually change. Affected only
        // says the model could fade them; most motions never use those morphs,
        // and exported VMDs often contain tracks that stay at weight zero.
        public bool[] GetAnimated(MmdMotion motion)
        {
            var result = new bool[Affected.Length];
            if (motion == null || motion.MorphMotions == null || !HasAffectedMaterials) return result;
            for (var i = 0; i < _morphs.Length; i++)
            {
                List<KeyValuePair<int, MorphKeyframe>> track;
                if (!motion.MorphMotions.TryGetValue(_morphs[i].Name, out track) || track == null) continue;
                foreach (var key in track)
                {
                    if (Math.Abs(key.Value.Weight) < 0.000001f) continue;
                    MarkAnimated(i, result);
                    break;
                }
            }
            for (var i = 0; i < result.Length; i++) result[i] &= Affected[i];
            return result;
        }

        private void MarkAnimated(int index, bool[] result)
        {
            if (index < 0 || index >= _morphs.Length || _visiting[index]) return;
            _visiting[index] = true;
            var morph = _morphs[index];
            if (morph.Type == Morph.MorphType.MorphTypeGroup)
            {
                foreach (Morph.GroupMorph data in morph.MorphDatas)
                    if (Math.Abs(data.MorphRate) >= 0.000001f) MarkAnimated(data.MorphIndex, result);
            }
            else if (morph.Type == Morph.MorphType.MorphTypeMaterial)
            {
                foreach (Morph.MaterialMorph data in morph.MorphDatas)
                {
                    var neutral = data.Method == Morph.MaterialMorph.MaterialMorphMethod.MorphMatMul ? 1f : 0f;
                    if (data.Diffuse.a == neutral && data.EdgeColor.a == neutral) continue;
                    for (var i = 0; i < result.Length; i++)
                        if (data.Global || data.MaterialIndex == -1 || data.MaterialIndex == i) result[i] = true;
                }
            }
            _visiting[index] = false;
        }

        public void Evaluate(MmdMotion motion, double time)
        {
            EvaluateIfChanged(motion, time, true);
        }

        public bool EvaluateIfChanged(MmdMotion motion, double time, bool force = false)
        {
            var changed = force || !_evaluated || !ReferenceEquals(motion, _previousMotion);
            for (var i = 0; i < _morphs.Length; i++)
            {
                if (_morphs[i].Type != Morph.MorphType.MorphTypeMaterial && _morphs[i].Type != Morph.MorphType.MorphTypeGroup) continue;
                var weight = motion == null ? 0 : motion.GetMorphWeight(_morphs[i].Name, time);
                if (_weights[i] != weight) changed = true;
                _weights[i] = weight;
            }
            if (!changed) return false;
            for (var i = 0; i < Alpha.Length; i++)
            {
                _multiply[i].Init(1);
                _add[i].Init(0);
            }
            if (motion != null)
                for (var i = 0; i < _morphs.Length; i++)
                    if ((_morphs[i].Type == Morph.MorphType.MorphTypeMaterial ||
                         _morphs[i].Type == Morph.MorphType.MorphTypeGroup) && motion.MorphMotions.ContainsKey(_morphs[i].Name))
                        Apply(i, _weights[i]);
            for (var i = 0; i < Alpha.Length; i++)
            {
                var material = _model.Parts[i].Material;
                var mul = _multiply[i]; var add = _add[i]; var value = Values[i];
                value.Diffuse = Vector4.Scale(material.DiffuseColor, mul.Diffuse) + add.Diffuse;
                value.Specular = Vector4.Scale(material.SpecularColor, mul.Specular) + add.Specular;
                value.Ambient = Vector4.Scale(material.AmbientColor, mul.Ambient) + add.Ambient;
                value.Shininess = Mathf.Max(0, material.Shiness * mul.Shininess + add.Shininess);
                value.EdgeColor = Vector4.Scale(material.EdgeColor, mul.EdgeColor) + add.EdgeColor;
                value.EdgeSize = Mathf.Max(0, material.EdgeSize * mul.EdgeSize + add.EdgeSize);
                Alpha[i] = new Vector2(Mathf.Clamp01(value.Diffuse.w), Mathf.Clamp01(value.EdgeColor.w));
            }
            _previousMotion = motion; _evaluated = true; return true;
        }

        private void Apply(int index, float weight)
        {
            if (Math.Abs(weight) < 0.000001f || index < 0 || index >= _visiting.Length || _visiting[index]) return;
            _visiting[index] = true;
            var morph = _morphs[index];
            if (morph.Type == Morph.MorphType.MorphTypeGroup)
            {
                foreach (Morph.GroupMorph data in morph.MorphDatas) Apply(data.MorphIndex, weight * data.MorphRate);
            }
            else if (morph.Type == Morph.MorphType.MorphTypeMaterial)
            {
                foreach (Morph.MaterialMorph data in morph.MorphDatas)
                {
                    for (var i = 0; i < Alpha.Length; i++)
                    {
                        if (!data.Global && data.MaterialIndex != -1 && data.MaterialIndex != i) continue;
                        var multiply = data.Method == Morph.MaterialMorph.MaterialMorphMethod.MorphMatMul;
                        var target = multiply ? _multiply[i] : _add[i];
                        target.Diffuse = Accumulate(target.Diffuse, data.Diffuse, weight, multiply);
                        target.Specular = Accumulate(target.Specular, data.Specular, weight, multiply);
                        target.Ambient = Accumulate(target.Ambient, data.Ambient, weight, multiply);
                        target.EdgeColor = Accumulate(target.EdgeColor, data.EdgeColor, weight, multiply);
                        target.Shininess = multiply ? target.Shininess * (1 + (data.Shiness - 1) * weight) : target.Shininess + data.Shiness * weight;
                        target.EdgeSize = multiply ? target.EdgeSize * (1 + (data.EdgeSize - 1) * weight) : target.EdgeSize + data.EdgeSize * weight;
                        target.Texture = Accumulate(target.Texture, data.Texture, weight, multiply);
                        target.SubTexture = Accumulate(target.SubTexture, data.SubTexture, weight, multiply);
                        target.ToonTexture = Accumulate(target.ToonTexture, data.ToonTexture, weight, multiply);
                    }
                }
            }
            _visiting[index] = false;
        }
        private static Vector4 Accumulate(Vector4 current, Vector4 value, float weight, bool multiply)
        {
            return multiply ? Vector4.Scale(current, Vector4.one + (value - Vector4.one) * weight) : current + value * weight;
        }
    }

    // Compatibility with clients using the earlier opacity-only evaluator.
    public sealed class MaterialOpacityMorph : MaterialMorphEvaluator
    {
        public MaterialOpacityMorph(MmdModel model) : base(model) { }
    }

    public class MaterialImage
    {
        public Vector4 Diffuse { get; set; }
        public Vector4 Specular { get; set; }
        public Vector4 Ambient { get; set; }
        public float Shininess { get; set; }
        public Vector4 EdgeColor { get; set; }
        public float EdgeSize { get; set; }
        public Vector4 Texture { get; set; }
        public Vector4 SubTexture { get; set; }
        public Vector4 ToonTexture { get; set; }

        public MaterialImage(float value)
        {
            Init(value);
        }

        public void Init(float value) {
            var seed = new Vector4();
            seed[0] = seed[1] = seed[2] = seed[3] = Shininess = EdgeSize = value;
            Diffuse = Specular = Ambient = EdgeColor = Texture = SubTexture = ToonTexture = seed;
        }
    }
}
