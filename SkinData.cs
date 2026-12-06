using System;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;

namespace CK3Browser {
    internal sealed class SkinData {
        public string Key;
        public string[] Names;
        public Matrix4x4[] Bind, Inverse;
        public int[] Parents;
        public ushort[] Joints;
        public float[] Weights;

        public Matrix4x4 Local(int bone) { return Parents[bone] < 0 ? Bind[bone] : Bind[bone] * Inverse[Parents[bone]]; }
        public static float[] Flatten(Matrix4x4 m) {
            return new[] { m.M11,m.M12,m.M13,m.M14,m.M21,m.M22,m.M23,m.M24,m.M31,m.M32,m.M33,m.M34,m.M41,m.M42,m.M43,m.M44 };
        }

        public static SkinData Read(ModelPart part) {
            if (part.Skeleton == null || part.BoneIndices == null || part.Weights == null) return null;
            var bones = part.Skeleton.Blocks.OrderBy(b => b.Get<int[]>("ix", new[] {-1})[0]).ToList();
            int vertexCount = part.Positions.Length / 3;
            if (bones.Count == 0 || bones.Count > 65535 || part.BoneIndices.Length != part.Weights.Length ||
                part.Weights.Length % vertexCount != 0) return null;
            int stride = part.Weights.Length / vertexCount;
            if (stride < 1 || stride > 4) return null;
            var joints = new ushort[vertexCount * 4];
            var weights = new float[joints.Length];
            for (int v = 0; v < vertexCount; v++) {
                float total = 0;
                for (int k = 0; k < stride; k++) {
                    int j = part.BoneIndices[v * stride + k];
                    float w = part.Weights[v * stride + k];
                    if (j < 0 || j >= bones.Count || !(w > 0) || Single.IsInfinity(w)) continue;
                    joints[v * 4 + k] = (ushort)j; weights[v * 4 + k] = w; total += w;
                }
                if (total > 0) for (int k = 0; k < 4; k++) weights[v * 4 + k] /= total;
                else weights[v * 4] = 1;
            }
            var inverse = new Matrix4x4[bones.Count];
            var bind = new Matrix4x4[bones.Count];
            var parents = new int[bones.Count];
            var key = new StringBuilder();
            for (int i = 0; i < bones.Count; i++) {
                var bone = bones[i];
                var t = bone.Get<float[]>("tx");
                if (t?.Length != 12 || bone.Get<int[]>("ix", new[] {-1})[0] != i) return null;
                inverse[i] = new Matrix4x4(t[0],t[1],-t[2],0,t[3],t[4],-t[5],0,-t[6],-t[7],t[8],0,t[9],t[10],-t[11],1);
                if (!Matrix4x4.Invert(inverse[i], out bind[i])) return null;
                parents[i] = bone.Get<int[]>("pa", new[] {-1})[0];
                if (parents[i] >= i || parents[i] < -1) return null;
                key.Append(bone.Name).Append('|').Append(parents[i]).Append('|');
                foreach (float number in t) key.Append(number.ToString("R", CultureInfo.InvariantCulture)).Append(',');
            }
            return new SkinData {
                Key = key.ToString(), Names = bones.Select(bone => bone.Name.Split(':').Last()).ToArray(),
                Bind = bind, Inverse = inverse, Parents = parents, Joints = joints, Weights = weights
            };
        }
    }
}
