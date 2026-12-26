using System.Collections.Generic;
using UnityEngine;

namespace XrtAvatarPlugin.Presentation
{
    // UV1.x >= 0 is still the 128-slot caption. Negative values tag the parts
    // of the case so paper, binding and letters share the same draw call.
    internal static class SketchbookMesh
    {
        internal const float Width = .23f;
        internal const float Height = .15f;
        private const float HalfDepth = .0045f;
        private const int Rings = 12;

        internal static Mesh Create()
        {
            var vertices = new List<Vector3>();
            var uv = new List<Vector2>();
            var cells = new List<Vector2>();
            var indices = new List<int>();

            void Vertex(Vector3 p, Vector2 tex, float part, float data = 0)
            {
                vertices.Add(p);
                uv.Add(tex);
                cells.Add(new Vector2(part, data));
            }

            void Quad(int a, int b, int c, int d)
            {
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(a); indices.Add(c); indices.Add(d);
            }

            // Three points per corner. The shader uses their unit offsets to
            // round the fore-edge and the cover with the same editable radius.
            var rim = new List<Vector2>();
            var offsets = new List<Vector2>();
            for (int corner = 0; corner < 4; ++corner)
            {
                var sign = new Vector2(corner == 0 || corner == 3 ? 1 : -1, corner < 2 ? 1 : -1);
                for (int step = 0; step <= 2; ++step)
                {
                    float angle = (2 * corner + step) * Mathf.PI / 4;
                    rim.Add(sign * .5f);
                    offsets.Add(new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) - sign);
                }
            }
            int n = rim.Count;
            for (int face = 0; face < 2; ++face)
            {
                float z = face == 0 ? -HalfDepth : HalfDepth;
                for (int i = 0; i < n; ++i)
                    Vertex(new Vector3(rim[i].x, rim[i].y, z), offsets[i], -2 - face);
                for (int i = 1; i < n - 1; ++i)
                {
                    indices.Add(face * n);
                    indices.Add(face * n + (face == 0 ? i + 1 : i));
                    indices.Add(face * n + (face == 0 ? i : i + 1));
                }
            }
            for (int i = 0; i < n; ++i)
            {
                int j = (i + 1) % n;
                int start = vertices.Count;
                float light = .89f + .05f * (rim[i].y + rim[j].y) - .03f * (rim[i].x + rim[j].x);
                for (int face = 0; face < 2; ++face)
                {
                    Vertex(vertices[face * n + i], offsets[i], -4, light);
                    Vertex(vertices[face * n + j], offsets[j], -4, light);
                }
                Quad(start, start + 1, start + 3, start + 2);
            }

            // Tight oriented boxes bound the analytic rings. Their local X
            // coordinate is in UV1.y and the cross section is in UV0.
            var box = new[] { new Vector2(-1,-1), new Vector2(1,-1), new Vector2(1,1), new Vector2(-1,1) };
            for (int ring = 0; ring < Rings; ++ring)
            {
                float x = ((ring + .5f) / Rings - .5f) * .94f;
                int start = vertices.Count;
                for (int face = 0; face < 2; ++face)
                    foreach (var point in box)
                        Vertex(new Vector3(x, .49f, 0), point, -5, face * 2 - 1);
                Quad(start, start + 3, start + 2, start + 1);
                Quad(start + 4, start + 5, start + 6, start + 7);
                for (int i = 0; i < 4; ++i)
                {
                    int j = (i + 1) % 4;
                    Quad(start + i, start + j, start + j + 4, start + i + 4);
                }
            }

            var corners = new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up };
            for (int i = 0; i < CaptionAssets.SlotCount; ++i)
            {
                int start = vertices.Count;
                foreach (var c in corners)
                    Vertex(new Vector3(c.x - .5f, c.y - .5f, -HalfDepth - .0003f), c, i);
                Quad(start, start + 3, start + 2, start + 1);
            }

            var mesh = new Mesh { name = "XRT Sketchbook" };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uv);
            mesh.SetUVs(1, cells);
            mesh.SetTriangles(indices, 0);
            mesh.bounds = new Bounds(new Vector3(0, .033f, 0), new Vector3(1, 1.066f, .026f));
            return mesh;
        }
    }
}
