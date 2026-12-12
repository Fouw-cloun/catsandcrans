#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace CatCooks.Food
{
    internal sealed class CodMeshAuthoring
    {
        private readonly List<Vector3> _points = new();
        private readonly List<Vector2> _uv = new();
        private readonly List<Color> _paint = new();
        private readonly List<int> _triangles = new();

        internal static Mesh Whole()
        {
            var m = new CodMeshAuthoring();
            m.Body(new[] { -1.32f, -1.12f, -.80f, -.40f, 0f, .40f, .74f, 1.02f, 1.25f, 1.32f },
                new[] {.045f,.09f,.18f,.31f,.39f,.39f,.34f,.23f,.135f,.04f},
                new[] {.045f,.055f,.10f,.16f,.21f,.235f,.22f,.18f,.11f,.04f}, .27f, 0f);
            m.Fin(new[] { new Vector3(-1.22f,.27f,0f), new Vector3(-1.69f,.57f,0f), new Vector3(-1.96f,.63f,0f),
                new Vector3(-1.75f,.30f,0f), new Vector3(-1.98f,.055f,0f), new Vector3(-1.69f,.105f,0f) });
            m.Fin(new[] { new Vector3(.65f,.50f,0f), new Vector3(.34f,.88f,0f),
                new Vector3(.12f,.83f,0f), new Vector3(-.25f,.53f,0f) });
            m.Fin(new[] { new Vector3(-.22f,.475f,0f), new Vector3(-.51f,.72f,0f),
                new Vector3(-.66f,.66f,0f), new Vector3(-.89f,.426f,0f) });
            m.Fin(new[] { new Vector3(-.79f,.39f,0f), new Vector3(-1.01f,.56f,0f), new Vector3(-1.14f,.34f,0f) });
            for (int side = -1; side <= 1; side += 2)
            {
                m.Fin(new[] { new Vector3(.53f,.31f,.17f*side), new Vector3(.13f,.239f,.48f*side),
                    new Vector3(-.30f,.19f,.45f*side), new Vector3(.22f,.185f,.20f*side) });
                m.Ellipsoid(new Vector3(1.005f, .367f, .157f * side), new Vector3(.107f,.090f,.066f), .62f);
                m.Ellipsoid(new Vector3(1.036f, .371f, .205f * side), new Vector3(.061f,.063f,.027f), .94f);
            }
            return m.ToMesh("Cod · whole");
        }

        internal static Mesh Frame()
        {
            var m = new CodMeshAuthoring();
            m.Ellipsoid(new Vector3(.98f, .228f, 0f), new Vector3(.34f,.206f,.205f), 0f);
            m.Ellipsoid(new Vector3(.40f,.142f,0f), new Vector3(.44f,.090f,.084f), 0f);
            m.Rod(new Vector3(.79f,.215f,0f), new Vector3(-1.42f,.18f,0f), .034f);
            for (int i = 0; i < 10; i++)
            {
                float x = .68f - i * .176f;
                float r = Mathf.Lerp(.24f, .10f, i / 9f);
                m.Ellipsoid(new Vector3(x,.198f,0f), new Vector3(.060f,.061f,.071f), .15f);
                for (int side = -1; side <= 1; side += 2)
                {
                    Vector3 middle = new(x - .084f,.12f,r*.73f*side);
                    m.Rod(new Vector3(x,.197f,0f), middle, .024f);
                    m.Rod(middle, new Vector3(x-.17f,.08f,r*side), .014f);
                }
            }
            m.Fin(new[] { new Vector3(-1.28f,.18f,0f), new Vector3(-1.63f,.41f,0f),
                new Vector3(-1.81f,.46f,0f), new Vector3(-1.66f,.20f,0f), new Vector3(-1.83f,.045f,0f),
                new Vector3(-1.62f,.078f,0f) });
            for (int side = -1; side <= 1; side += 2)
                m.Ellipsoid(new Vector3(1.03f,.288f,.188f*side),new Vector3(.076f,.068f,.026f),.94f);
            return m.ToMesh("Cod · head, spine and tail");
        }

        internal static Mesh Fillet()
        {
            var m = new CodMeshAuthoring();
            m.Body(new[] { -.87f,-.79f,-.67f,-.52f,-.34f,-.15f,.05f,.26f,.44f,.57f,.69f,.74f },
                new[] { .025f,.055f,.086f,.135f,.184f,.22f,.263f,.278f,.268f,.235f,.18f,.044f },
                new[] { .014f,.025f,.041f,.052f,.069f,.079f,.092f,.102f,.094f,.085f,.066f,.024f }, .103f, 0f, true);
            return m.ToMesh("Cod · fillet");
        }

        private void Body(float[] xs, float[] zs, float[] ys, float cy, float mark, bool fillet = false)
        {
            const int around = 32;
            int first = _points.Count;
            for (int j = 0; j < xs.Length; j++)
            for (int i = 0; i < around; i++)
            {
                float a = i * (2f * Mathf.PI / around);
                float ripple = fillet ? 1f + .043f * Mathf.Sin(a*4f+j*.97f) + .026f*Mathf.Cos(a*7f+j*.47f) : 1f;
                float z = Mathf.Cos(a) * zs[j] * ripple;
                if (fillet) z += .045f * Mathf.Sin(j * .31f);
                Add(new Vector3(xs[j], cy + Mathf.Sin(a)*ys[j]*ripple, z), mark);
            }
            Connect(first, xs.Length, around);
        }

        private void Rod(Vector3 start, Vector3 end, float radius)
        {
            Vector3 axis = end - start;
            if (axis.sqrMagnitude < .00001f) return;
            Vector3 u = Vector3.Cross(axis.normalized, Vector3.up);
            if (u.sqrMagnitude < .01f) u = Vector3.right;
            u.Normalize();
            Vector3 v = Vector3.Cross(u, axis.normalized);
            int first = _points.Count;
            for (int ring = 0; ring < 2; ring++)
            for (int i = 0; i < 10; i++)
            {
                float a = i * (2f*Mathf.PI/10);
                Add((ring == 0 ? start : end) + radius * (u*Mathf.Cos(a) + v*Mathf.Sin(a)), .02f);
            }
            Connect(first, 2, 10);
        }

        private void Ellipsoid(Vector3 center, Vector3 extents, float mark)
        {
            int first = _points.Count;
            const int layers = 10, sides = 16;
            for (int j = 0; j <= layers; j++)
            {
                float t = Mathf.Lerp(.01f, Mathf.PI-.01f, j/(float)layers);
                for (int i = 0; i < sides; i++)
                {
                    float a = i*(2f*Mathf.PI/sides);
                    Add(center + Vector3.Scale(new Vector3(-Mathf.Cos(t),Mathf.Sin(t)*Mathf.Sin(a),
                        Mathf.Sin(t)*Mathf.Cos(a)), extents), mark);
                }
            }
            Connect(first, layers+1, sides);
        }

        private void Connect(int first, int rings, int sides)
        {
            for (int r = 0; r < rings-1; r++)
            for (int i = 0; i < sides; i++)
            {
                int a = first + r*sides+i, b = first + r*sides+(i+1)%sides;
                Face(a,a+sides,b); Face(b,a+sides,b+sides);
            }
            for (int i = 1; i < sides-1; i++)
            {
                Face(first,first+i,first+i+1);
                int last = first + (rings-1)*sides;
                Face(last,last+i+1,last+i);
            }
        }

        private void Fin(Vector3[] outline)
        {
            int at = _points.Count;
            Vector3 middle = Vector3.zero;
            foreach (Vector3 point in outline) middle += point;
            middle /= outline.Length;
            Add(middle + Vector3.forward*.03f, .29f);
            Add(middle - Vector3.forward*.03f, .29f);
            foreach (Vector3 point in outline) Add(point, .36f);
            for (int i = 0; i < outline.Length; i++)
            {
                int next = (i+1)%outline.Length;
                Face(at,at+2+i,at+2+next); Face(at+1,at+2+next,at+2+i);
            }
        }

        private void Add(Vector3 position, float region)
        {
            _points.Add(position);
            _uv.Add(new Vector2(position.x,position.z));
            _paint.Add(new Color(region,0f,0f,1f));
        }

        private void Face(int a,int b,int c)
        {
            _triangles.Add(a); _triangles.Add(b); _triangles.Add(c);
        }

        private Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            m.SetVertices(_points); m.SetUVs(0,_uv); m.SetColors(_paint); m.SetTriangles(_triangles,0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }
    }
}
#endif
