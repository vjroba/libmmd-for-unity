using System;
using System.Collections.Generic;
using LibMMD.Model;
using UnityEngine;

namespace LibMMD.Motion
{
    // Display-time evaluation, independent of the physics worker's mutable poser.
    public sealed class UvMorphEvaluator
    {
        private readonly Morph[] morphs;
        private readonly Vector4[][] rest;
        private readonly List<int> roots = new List<int>();
        private readonly bool[] visiting;
        private readonly float[] weights;
        private MmdMotion previousMotion;
        private bool evaluated;
        public Vector4[][] Coordinates { get; private set; }
        public bool HasData { get; private set; }

        public UvMorphEvaluator(MmdModel model)
        {
            morphs = model.Morphs ?? new Morph[0]; visiting = new bool[morphs.Length];
            var channels = 1 + Mathf.Clamp(model.ExtraUvNumber, 0, 4);
            rest = new Vector4[channels][]; Coordinates = new Vector4[channels][];
            for (var channel = 0; channel < channels; channel++)
            {
                rest[channel] = new Vector4[model.Vertices.Length];
                Coordinates[channel] = new Vector4[model.Vertices.Length];
                for (var i = 0; i < model.Vertices.Length; i++)
                {
                    var vertex = model.Vertices[i];
                    rest[channel][i] = channel == 0 ? new Vector4(vertex.UvCoordinate.x, 1 - vertex.UvCoordinate.y, 0, 0) :
                        vertex.ExtraUvCoordinate != null && channel <= vertex.ExtraUvCoordinate.Length ? vertex.ExtraUvCoordinate[channel - 1] : Vector4.zero;
                }
            }
            for (var i = 0; i < morphs.Length; i++) if (ContainsUv(i)) roots.Add(i);
            weights = new float[roots.Count]; HasData = channels > 1 || roots.Count > 0;
            Evaluate(null, 0);
        }
        private bool ContainsUv(int index)
        {
            if (index < 0 || index >= morphs.Length || visiting[index]) return false;
            var morph = morphs[index]; var channel = (int)morph.Type - (int)Morph.MorphType.MorphTypeUv;
            if (channel >= 0 && channel < rest.Length) return morph.MorphDatas.Length > 0;
            if (morph.Type != Morph.MorphType.MorphTypeGroup) return false;
            visiting[index] = true;
            foreach (Morph.GroupMorph data in morph.MorphDatas)
                if (ContainsUv(data.MorphIndex)) { visiting[index] = false; return true; }
            visiting[index] = false; return false;
        }
        // True means UV buffers changed. Repeated evaluation never accumulates offsets.
        public bool Evaluate(MmdMotion motion, double time, bool force = false)
        {
            var changed = force || !evaluated || !ReferenceEquals(previousMotion, motion);
            for (var i = 0; i < roots.Count; i++)
            {
                var weight = motion == null ? 0 : motion.GetMorphWeight(morphs[roots[i]].Name, time);
                if (weights[i] != weight) changed = true;
                weights[i] = weight;
            }
            if (!changed) return false;
            for (var channel = 0; channel < rest.Length; channel++) Array.Copy(rest[channel], Coordinates[channel], rest[channel].Length);
            for (var i = 0; i < roots.Count; i++) Apply(roots[i], weights[i]);
            previousMotion = motion; evaluated = true; return true;
        }
        private void Apply(int index, float weight)
        {
            if (Math.Abs(weight) < .000001f || index < 0 || index >= morphs.Length || visiting[index]) return;
            visiting[index] = true;
            var morph = morphs[index];
            if (morph.Type == Morph.MorphType.MorphTypeGroup)
                foreach (Morph.GroupMorph data in morph.MorphDatas) Apply(data.MorphIndex, weight * data.MorphRate);
            else
            {
                var channel = (int)morph.Type - (int)Morph.MorphType.MorphTypeUv;
                if (channel >= 0 && channel < Coordinates.Length)
                    foreach (Morph.UvMorph data in morph.MorphDatas)
                    {
                        if (data.VertexIndex < 0 || data.VertexIndex >= Coordinates[channel].Length) continue;
                        var offset = data.Offset;
                        if (channel == 0) offset.y = -offset.y; // Unity base UV uses 1-v.
                        Coordinates[channel][data.VertexIndex] += offset * weight;
                    }
            }
            visiting[index] = false;
        }
    }
}
