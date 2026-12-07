using UnityEngine;

public static class DragCubeFastMath
{
    public interface ICurves
    {
        float Surface(float normalizedDot, int face);
        float Coefficient(float weight, int face);
        float Multiplier();
        double Lift(float dot, int face);
    }

    public static void Evaluate<T>(Vector3 direction, Vector3[] faces, float[] occluded, float[] drag, float[] depth,
        ref T curves, ref DragCubeList.CubeData result) where T : struct, ICurves
    {
        float positiveDotSum = 0f;
        result.Reset();
        result.dragVector = direction;
        for (int i = 0; i < 6; i++)
        {
            Vector3 face = faces[i];
            float dot = Vector3.Dot(direction, face);
            float normalized = (dot + 1f) * 0.5f;
            float area = occluded[i] * curves.Surface(normalized, i);
            float weight = drag[i];
            result.area += area;
            float coefficient = weight < 1f ? curves.Coefficient(weight, i) : weight;
            result.areaDrag += area * coefficient;
            result.crossSectionalArea += occluded[i] * Mathf.Clamp01(dot);
            float inverse = weight < 1f && weight > 0.01f ? 1f / weight : 1f;
            result.exposedArea += area / curves.Multiplier() * inverse;
            if (dot > 0f)
            {
                positiveDotSum += dot;
                double lift = curves.Lift(dot, i);
                if (!double.IsNaN(lift))
                    result.liftForce += -face * (dot * occluded[i] * drag[i] * (float)lift);
                result.depth += dot * depth[i];
                result.taperDot += dot * inverse;
            }
        }
        if (positiveDotSum > 0f)
        {
            float reciprocal = 1f / positiveDotSum;
            result.depth *= reciprocal;
            result.taperDot *= reciprocal;
        }
        if (result.area > 0f)
        {
            result.dragCoeff = result.areaDrag / result.area;
            result.areaDrag = result.area * result.dragCoeff;
        }
        else result.dragCoeff = (result.areaDrag = 0f);
    }

    static bool Equal(float a, float b) { return DragPowCache.ToWord(a) == DragPowCache.ToWord(b); }
    static bool Equal(Vector3 a, Vector3 b) { return Equal(a.x, b.x) && Equal(a.y, b.y) && Equal(a.z, b.z); }

    public static string Difference(DragCubeList.CubeData a, DragCubeList.CubeData b)
    {
        if (!Equal(a.dragVector, b.dragVector)) return "dragVector";
        if (!Equal(a.liftForce, b.liftForce)) return "liftForce";
        if (!Equal(a.area, b.area)) return "area";
        if (!Equal(a.areaDrag, b.areaDrag)) return "areaDrag";
        if (!Equal(a.depth, b.depth)) return "depth";
        if (!Equal(a.crossSectionalArea, b.crossSectionalArea)) return "crossSectionalArea";
        if (!Equal(a.exposedArea, b.exposedArea)) return "exposedArea";
        if (!Equal(a.dragCoeff, b.dragCoeff)) return "dragCoeff";
        return Equal(a.taperDot, b.taperDot) ? null : "taperDot";
    }
}
