using Grasshopper;
using Grasshopper.Kernel;
using Grasshopper.Kernel.Parameters;
using Planthopper.Properties;
using Rhino;
using Rhino.Geometry;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace Planthopper
{
    public class CycloidalDriveComp : GH_Component
    {
        private bool _useDegrees;
        public CycloidalDriveComp() : base("Cycloidal Drive", "Cycloid", "Create a cycloidal drive", "Planthopper", "Gear")
        { }
        protected override void RegisterInputParams(GH_InputParamManager pManager)
        {
            pManager.AddPlaneParameter("Plane", "P", "Plane", GH_ParamAccess.item, Plane.WorldXY);
            pManager.AddIntegerParameter("PinCount", "N", "Number of housing pins.\nThe reduction ratio is N - 1.", GH_ParamAccess.item, 31);
            pManager.AddNumberParameter("PinCircle", "PC", "Radius of the housing pin circle", GH_ParamAccess.item, 35.0);
            pManager.AddNumberParameter("PinRadius", "PR", "Radius of the housing pins", GH_ParamAccess.item, 2.0);
            pManager.AddNumberParameter("Eccentricity", "E", "Eccentricity of the input shaft.\nMust be smaller than PinCircle / PinCount.", GH_ParamAccess.item, 0.8);
            pManager.AddNumberParameter("Clearance", "C", "Extra offset of the disc profile and the output holes.\n0 for metal, about 0.05 to 0.15 mm for 3D prints.", GH_ParamAccess.item, 0.0);
            pManager.AddIntegerParameter("OutputCount", "ON", "Number of output pins", GH_ParamAccess.item, 6);
            pManager.AddNumberParameter("OutputCircle", "OC", "Radius of the output pin circle", GH_ParamAccess.item, 19.0);
            pManager.AddNumberParameter("OutputRadius", "OR", "Radius of the output pins", GH_ParamAccess.item, 3.0);
            pManager.AddNumberParameter("Hole", "H", "Radius of the centre hole of the disc (eccentric bearing).\n0 for no hole.", GH_ParamAccess.item, 12.0);
            pManager.AddBooleanParameter("TwoDiscs", "T", "Add a second disc, offset by 180°", GH_ParamAccess.item, true);
            pManager.AddIntegerParameter("Samples", "S", "Number of sample points per lobe", GH_ParamAccess.item, 40);
            pManager.AddAngleParameter("Rotation", "R", "Rotation of the input shaft.\nConnect a Counter to animate the drive.", GH_ParamAccess.item, 0);
        }
        protected override void RegisterOutputParams(GH_OutputParamManager pManager)
        {
            pManager.AddCurveParameter("Disc1", "D1", "First disc (profile, centre hole, output holes)", GH_ParamAccess.list);
            pManager.AddCurveParameter("Disc2", "D2", "Second disc.\nIts output holes are rotated by half a lobe, so it usually differs from the first disc.", GH_ParamAccess.list);
            pManager.AddCurveParameter("Pins", "P", "Housing pins", GH_ParamAccess.list);
            pManager.AddCurveParameter("OutputPins", "OP", "Output pins", GH_ParamAccess.list);
            pManager.AddNumberParameter("Ratio", "i", "Transmission ratio.\nNegative because the output turns opposite to the input.", GH_ParamAccess.item);
            pManager.AddNumberParameter("OutputRotation", "OR", "Rotation of the output in radians", GH_ParamAccess.item);
            pManager.AddTextParameter("Info", "I", "Dimensions and design checks", GH_ParamAccess.list);
        }
        protected override void BeforeSolveInstance()
        {
            _useDegrees = false;
            if (Params.Input[12] is Param_Number p)
                _useDegrees = p.UseDegrees;
        }
        protected override void SolveInstance(IGH_DataAccess dataAccess)
        {
            var plane = Plane.WorldXY;
            int n = 0, outCount = 0, samples = 0;
            double pinCircle = 0.0, pinRad = 0.0, ecc = 0.0, clearance = 0.0;
            double outCircle = 0.0, outRad = 0.0, hole = 0.0, rotation = 0.0;
            var twoDiscs = true;
            dataAccess.GetData(0, ref plane);
            dataAccess.GetData(1, ref n);
            dataAccess.GetData(2, ref pinCircle);
            dataAccess.GetData(3, ref pinRad);
            dataAccess.GetData(4, ref ecc);
            dataAccess.GetData(5, ref clearance);
            dataAccess.GetData(6, ref outCount);
            dataAccess.GetData(7, ref outCircle);
            dataAccess.GetData(8, ref outRad);
            dataAccess.GetData(9, ref hole);
            dataAccess.GetData(10, ref twoDiscs);
            dataAccess.GetData(11, ref samples);
            dataAccess.GetData(12, ref rotation);
            n = Math.Abs(n);
            pinCircle = Math.Abs(pinCircle);
            pinRad = Math.Abs(pinRad);
            ecc = Math.Abs(ecc);
            clearance = Math.Abs(clearance);
            outCount = Math.Abs(outCount);
            outCircle = Math.Abs(outCircle);
            outRad = Math.Abs(outRad);
            hole = Math.Abs(hole);
            samples = Math.Max(8, samples);
            rotation = _useDegrees ? RhinoMath.ToRadians(rotation) : rotation;
            if (n < 3)
            {
                n = 3;
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, "Number of housing pins must be larger than or equal to 3");
            }

            var lobes = n - 1;
            var offset = pinRad + clearance;
            var outHole = outRad + ecc + clearance;
            var outRotation = -rotation / lobes;
            Message = $"{lobes} : 1";

            var info = new List<string>();
            var valid = Check(info, n, pinCircle, pinRad, ecc, offset, outCount, outCircle, outRad, outHole, hole);
            dataAccess.SetData(4, -(double)lobes);
            dataAccess.SetData(5, outRotation);
            dataAccess.SetDataList(6, info);
            if (!valid) return;

            var profile = Profile(n, pinCircle, ecc, offset, samples);
            if (profile == null || !profile.IsClosed)
            {
                AddRuntimeMessage(GH_RuntimeMessageLevel.Error, "Failed to create a closed disc profile");
                return;
            }

            var toPlane = Transform.PlaneToPlane(Plane.WorldXY, plane);
            var disc1 = Disc(profile, hole, outCount, outCircle, outHole, 0.0);
            dataAccess.SetDataList(0, Place(disc1, toPlane * DiscMotion(rotation, ecc, lobes)));
            if (twoDiscs)
            {
                // Half a lobe of rotation keeps the holes of the second disc aligned with the output pins
                var disc2 = Disc(profile, hole, outCount, outCircle, outHole, Math.PI / lobes);
                dataAccess.SetDataList(1, Place(disc2, toPlane * DiscMotion(rotation + Math.PI, ecc, lobes)));
            }
            dataAccess.SetDataList(2, Place(Circles(n, pinCircle, pinRad, 0.0), toPlane));
            dataAccess.SetDataList(3, Place(Circles(outCount, outCircle, outRad, outRotation), toPlane));
        }

        private bool Check(List<string> info, int n, double pinCircle, double pinRad, double ecc, double offset,
            int outCount, double outCircle, double outRad, double outHole, double hole)
        {
            var tolerance = Utility.DocumentTolerance();
            if (pinRad < tolerance || ecc < tolerance || outCount > 0 && outRad < tolerance)
                return Fail(info, "Pin radii and eccentricity must be larger than the document tolerance");
            if (ecc * n >= pinCircle)
                return Fail(info, $"Eccentricity must be smaller than PinCircle / PinCount = {pinCircle / n:0.###}");

            var rootRad = pinCircle - ecc - offset;
            var tipRad = pinCircle + ecc - offset;
            info.Add($"Disc root radius {rootRad:0.###}, tip radius {tipRad:0.###}");

            var valid = true;
            var lobeRad = MinLobeRadius(n, pinCircle, ecc);
            info.Add($"Smallest lobe radius before offset {lobeRad:0.###}, offset {offset:0.###}");
            if (offset >= lobeRad)
                valid = Fail(info, $"Disc profile intersects itself. PinRadius + Clearance must be smaller than {lobeRad:0.###}");

            var gap = 2.0 * (pinCircle * Math.Sin(Math.PI / n) - pinRad);
            info.Add($"Gap between housing pins {gap:0.###}");
            if (gap <= 0.0)
                valid = Fail(info, "Housing pins overlap");

            var minWeb = 2.0 * RhinoMath.UnitScale(UnitSystem.Millimeters, RhinoDoc.ActiveDoc?.ModelUnitSystem ?? UnitSystem.Millimeters);
            if (outCount == 0)
                return CheckWeb(info, "centre hole and disc profile", rootRad - hole, minWeb) && valid;
            valid &= CheckWeb(info, "output holes and disc profile", rootRad - outCircle - outHole, minWeb);
            if (hole >= tolerance)
                valid &= CheckWeb(info, "output holes and centre hole", outCircle - outHole - hole, minWeb);
            if (outCount > 1)
                valid &= CheckWeb(info, "neighbouring output holes", 2.0 * (outCircle * Math.Sin(Math.PI / outCount) - outHole), minWeb);
            return valid;
        }
        private bool CheckWeb(List<string> info, string label, double web, double minWeb)
        {
            info.Add($"Wall between {label} {web:0.###}");
            if (web <= 0.0)
                return Fail(info, $"No material left between {label}");
            if (web < minWeb)
                AddRuntimeMessage(GH_RuntimeMessageLevel.Warning, $"Wall between {label} is only {web:0.###}");
            return true;
        }
        private bool Fail(List<string> info, string message)
        {
            info.Add($"Error: {message}");
            AddRuntimeMessage(GH_RuntimeMessageLevel.Error, message);
            return false;
        }

        /// <summary>
        /// Smallest radius of curvature on the convex part of the pitch curve.
        /// The pitch curve is the path of a housing pin centre seen from the disc: R·e^(it) - E·e^(iNt)
        /// </summary>
        private static double MinLobeRadius(int n, double r, double e)
        {
            const int steps = 500;
            var min = double.MaxValue;
            // Half a lobe is enough because of symmetry
            for (var i = 0; i <= steps; i++)
            {
                var t = Math.PI / (n - 1) * i / steps;
                var dx = -r * Math.Sin(t) + e * n * Math.Sin(n * t);
                var dy = r * Math.Cos(t) - e * n * Math.Cos(n * t);
                var ddx = -r * Math.Cos(t) + e * n * n * Math.Cos(n * t);
                var ddy = -r * Math.Sin(t) + e * n * n * Math.Sin(n * t);
                var cross = dx * ddy - dy * ddx;
                if (cross > 0.0)
                    min = Math.Min(min, Math.Pow(dx * dx + dy * dy, 1.5) / cross);
            }
            return min;
        }
        /// <summary>
        /// Point of the disc profile, the pitch curve offset inwards
        /// </summary>
        private static Point3d ProfilePoint(int n, double r, double e, double offset, double t)
        {
            var dx = -r * Math.Sin(t) + e * n * Math.Sin(n * t);
            var dy = r * Math.Cos(t) - e * n * Math.Cos(n * t);
            var length = Math.Sqrt(dx * dx + dy * dy);
            return new Point3d(
                r * Math.Cos(t) - e * Math.Cos(n * t) - offset * dy / length,
                r * Math.Sin(t) - e * Math.Sin(n * t) + offset * dx / length,
                0.0);
        }
        /// <summary>
        /// Points of the whole disc profile. The last point is identical to the first one.
        /// </summary>
        private static Point3d[] ProfilePoints(int n, double r, double e, double offset, int samples)
        {
            var lobes = n - 1;
            // Equal steps of t leave the lobe roots, where the pins sit, with too few points.
            // Measure one lobe and space the points evenly along its length instead.
            var steps = samples * 20;
            var dt = 2.0 * Math.PI / lobes / steps;
            var lengths = new double[steps + 1];
            var previous = ProfilePoint(n, r, e, offset, 0.0);
            for (var i = 1; i <= steps; i++)
            {
                var point = ProfilePoint(n, r, e, offset, i * dt);
                lengths[i] = lengths[i - 1] + previous.DistanceTo(point);
                previous = point;
            }
            var pts = new Point3d[samples * lobes + 1];
            for (int i = 0, k = 0; i < samples; i++)
            {
                var target = lengths[steps] * i / samples;
                while (lengths[k + 1] < target) k++;
                var t = (k + (target - lengths[k]) / (lengths[k + 1] - lengths[k])) * dt;
                for (var j = 0; j < lobes; j++)
                    pts[j * samples + i] = ProfilePoint(n, r, e, offset, t + 2.0 * Math.PI * j / lobes);
            }
            pts[pts.Length - 1] = pts[0];
            return pts;
        }
        // The profile starts at a root on the x axis, where its tangent is exactly the y axis.
        // Using it at both ends makes the closed curve smooth at the seam.
        private static Curve Profile(int n, double r, double e, double offset, int samples) =>
            Curve.CreateInterpolatedCurve(ProfilePoints(n, r, e, offset, samples), 3, CurveKnotStyle.Chord, Vector3d.YAxis, Vector3d.YAxis);

        private static List<Curve> Disc(Curve profile, double hole, int outCount, double outCircle, double outHole, double phase)
        {
            var curves = new List<Curve> { profile };
            if (hole >= Utility.DocumentTolerance())
                curves.Add(new Circle(hole).ToNurbsCurve());
            curves.AddRange(Circles(outCount, outCircle, outHole, phase));
            return curves;
        }
        private static List<Curve> Circles(int count, double circleRad, double rad, double phase)
        {
            var circles = new List<Curve>(count);
            for (var i = 0; i < count; i++)
            {
                var a = 2.0 * Math.PI * i / count + phase;
                circles.Add(new Circle(new Point3d(circleRad * Math.Cos(a), circleRad * Math.Sin(a), 0.0), rad).ToNurbsCurve());
            }
            return circles;
        }
        private static Transform DiscMotion(double angle, double ecc, int lobes) =>
            Transform.Translation(ecc * Math.Cos(angle), ecc * Math.Sin(angle), 0.0) *
            Transform.Rotation(-angle / lobes, Point3d.Origin);
        private static List<Curve> Place(IEnumerable<Curve> curves, Transform xForm) =>
            curves.Select(c =>
            {
                var d = c.DuplicateCurve();
                d.Transform(xForm);
                return d;
            }).ToList();

        protected override Bitmap Icon => Resources.cycloidalDrive;
        public override GH_Exposure Exposure => GH_Exposure.primary;
        public override Guid ComponentGuid => new Guid("8359206A-DE38-459E-8C8F-DE08A5F6308B");
    }
}
