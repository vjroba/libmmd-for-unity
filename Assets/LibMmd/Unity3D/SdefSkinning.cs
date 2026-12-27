using System.Collections.Generic;
using LibMMD.Model;
using UnityEngine;

namespace LibMMD.Unity3D
{
    // CPU reference / compatibility path. Only SDEF vertices are evaluated here.
    // A rigid carrier bone lets Unity skin the corrected input without requiring
    // inversion of the weighted BDEF matrix (which is singular at a 180° bend).
    public sealed class SdefSkinning
    {
        private struct Entry
        {
            public int vertex;
            public SkinningOperator.Sdef data;
            public float weight0, weight1;
            public Vector3 rw0, rw1;
        }
        private sealed class MeshState
        {
            public Mesh mesh;
            public int[] mapping;
            public BoneWeight[] originalWeights, carrierWeights;
            public Vector3[] vertices, normals;
        }
        private readonly List<Entry> entries = new List<Entry>();
        private readonly List<int> usedBones = new List<int>();
        private readonly List<MeshState> meshes = new List<MeshState>();
        private readonly Transform root;
        private readonly Transform[] bones;
        private readonly Matrix4x4[] matrices, inverses;
        private readonly Quaternion[] rotations, inverseRotations;
        private readonly bool[] changedBones;
        private Matrix4x4[] bindposes;
        private readonly Vector3[] positions, normals, originalNormals;
        private bool enabled, hasPose;
        public int VertexCount { get { return entries.Count; } }

        internal SdefSkinning(MmdModel model, Transform root, Transform[] bones)
        {
            this.root = root; this.bones = bones;
            matrices = new Matrix4x4[bones.Length]; inverses = new Matrix4x4[bones.Length];
            rotations = new Quaternion[bones.Length]; inverseRotations = new Quaternion[bones.Length];
            changedBones = new bool[bones.Length];
            positions = new Vector3[model.Vertices.Length]; normals = new Vector3[positions.Length]; originalNormals = new Vector3[positions.Length];
            var used = new HashSet<int>();
            for (var i = 0; i < positions.Length; i++)
            {
                var vertex = model.Vertices[i]; positions[i] = vertex.Coordinate; normals[i] = originalNormals[i] = vertex.Normal;
                if (vertex.SkinningOperator.Type != SkinningOperator.SkinningType.SkinningSdef) continue;
                var data = (SkinningOperator.Sdef)vertex.SkinningOperator.Param;
                var w0 = Mathf.Clamp01(data.BoneWeight); var w1 = 1 - w0;
                var weightedR = data.R0 * w0 + data.R1 * w1;
                entries.Add(new Entry { vertex = i, data = data, weight0 = w0, weight1 = w1,
                    rw0 = data.C + (data.R0 - weightedR) * .5f,
                    rw1 = data.C + (data.R1 - weightedR) * .5f });
                used.Add(data.BoneId[0]); used.Add(data.BoneId[1]);
            }
            usedBones.AddRange(used);
        }
        internal void Attach(Mesh mesh, List<int> mapping = null)
        {
            if (bindposes == null) bindposes = mesh.bindposes;
            var state = new MeshState { mesh = mesh, mapping = mapping != null ? mapping.ToArray() : null,
                originalWeights = mesh.boneWeights, vertices = mesh.vertices, normals = mesh.normals };
            state.carrierWeights = (BoneWeight[])state.originalWeights.Clone();
            var byVertex = new Dictionary<int, SkinningOperator.Sdef>();
            foreach (var entry in entries) byVertex[entry.vertex] = entry.data;
            for (var i = 0; i < state.carrierWeights.Length; i++)
            {
                SkinningOperator.Sdef data;
                if (byVertex.TryGetValue(state.mapping != null ? state.mapping[i] : i, out data))
                    state.carrierWeights[i] = new BoneWeight { boneIndex0 = data.BoneId[0], weight0 = 1 };
            }
            meshes.Add(state);
        }
        // Reference equation: RW_i = C + (R_i - (w0 R0 + w1 R1)) / 2.
        // SDEF(p) = slerp(q0,q1,w1)(p-C) + w0 M0 RW0 + w1 M1 RW1.
        public static void Evaluate(SkinningOperator.Sdef data, Vector3 vertex, Vector3 normal,
            Matrix4x4 matrix0, Matrix4x4 matrix1, out Vector3 position, out Vector3 deformedNormal)
        {
            Evaluate(data, vertex, normal, matrix0, matrix1, matrix0.rotation, matrix1.rotation, out position, out deformedNormal);
        }
        private static void Evaluate(SkinningOperator.Sdef data, Vector3 vertex, Vector3 normal,
            Matrix4x4 matrix0, Matrix4x4 matrix1, Quaternion rotation0, Quaternion rotation1,
            out Vector3 position, out Vector3 deformedNormal)
        {
            var w0 = Mathf.Clamp01(data.BoneWeight); var w1 = 1 - w0;
            var weightedR = data.R0 * w0 + data.R1 * w1;
            var rw0 = data.C + (data.R0 - weightedR) * .5f;
            var rw1 = data.C + (data.R1 - weightedR) * .5f;
            var rotation = Quaternion.Slerp(rotation0, rotation1, w1);
            position = rotation * (vertex - data.C) + matrix0.MultiplyPoint3x4(rw0) * w0 + matrix1.MultiplyPoint3x4(rw1) * w1;
            deformedNormal = rotation * normal;
        }
        internal void Update(Vector3[] morphVertices, bool morphChanged, bool useSdef)
        {
            var toggled = enabled != useSdef;
            if (toggled)
            {
                foreach (var state in meshes) state.mesh.boneWeights = useSdef ? state.carrierWeights : state.originalWeights;
                enabled = useSdef; hasPose = false;
            }
            var poseChanged = false;
            if (useSdef)
            {
                var worldToModel = root.worldToLocalMatrix;
                foreach (var bone in usedBones)
                {
                    var matrix = worldToModel * bones[bone].localToWorldMatrix * bindposes[bone];
                    changedBones[bone] = !hasPose || !matrix.Equals(matrices[bone]);
                    if (changedBones[bone])
                    {
                        matrices[bone] = matrix; inverses[bone] = matrix.inverse;
                        rotations[bone] = matrix.rotation; inverseRotations[bone] = Quaternion.Inverse(rotations[bone]);
                        poseChanged = true;
                    }
                }
            }
            if (!morphChanged && !toggled && (!useSdef || !poseChanged)) return;
            if (morphChanged || !useSdef) System.Array.Copy(morphVertices, positions, positions.Length);
            if (useSdef)
            {
                foreach (var entry in entries)
                {
                    var data = entry.data; var b0 = data.BoneId[0]; var b1 = data.BoneId[1];
                    // A morph or mode change invalidates every corrected vertex;
                    // ordinary playback only invalidates vertices using changed bones.
                    if (!morphChanged && !toggled && !changedBones[b0] && !changedBones[b1]) continue;
                    var rotation = Quaternion.Slerp(rotations[b0], rotations[b1], entry.weight1);
                    var p = rotation * (morphVertices[entry.vertex] - data.C)
                        + matrices[b0].MultiplyPoint3x4(entry.rw0) * entry.weight0
                        + matrices[b1].MultiplyPoint3x4(entry.rw1) * entry.weight1;
                    var n = rotation * originalNormals[entry.vertex];
                    positions[entry.vertex] = inverses[b0].MultiplyPoint3x4(p);
                    normals[entry.vertex] = inverseRotations[b0] * n;
                }
                hasPose = true;
            }
            else if (toggled) System.Array.Copy(originalNormals, normals, normals.Length);
            foreach (var state in meshes)
            {
                if (state.mapping == null) { state.mesh.vertices = positions; state.mesh.normals = normals; }
                else
                {
                    for (var i = 0; i < state.mapping.Length; i++) { state.vertices[i] = positions[state.mapping[i]]; state.normals[i] = normals[state.mapping[i]]; }
                    state.mesh.vertices = state.vertices; state.mesh.normals = state.normals;
                }
            }
        }
    }
}
