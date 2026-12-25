// UserResponseKernel.cs -- a device kernel generated per problem for the extra time-domain responses of an element (user
// expressions, two-photon absorption, extra Kerr terms; Physics.DeviceResponses gives their C source).
//
// The kernel evaluates the complex index change U = dn_re + i dn_im at every sample of every row (1-D: one row of n samples;
// spatial: one row per transverse point) from the field in time (natural FFT order), binding the response variables
// (ExpressionTimeResponse.Vars) as the CPU does (EnvelopeProblem.Nonlinear, SpatialEnvelopeProblem.Nonlinear). The Kerr kernels
// (uf_env_kerr, uf_sp_kerr) then add U to the Kerr index change. Programs are compiled once per device context and source.
//
// Classes: UserResponseKernel
//   Name(code) -> kernel name        Source(code) -> program body (compiled with Kernels.Header)
//   Prepare(stream, code) -> name    compiles on first use
//   FieldName / FieldSource / PrepareField   the variant for carrier-resolved propagation (FieldStepper)
using System.Text.RegularExpressions;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Gpu
{
    public static class UserResponseKernel
    {
        public static string Name(DeviceResponseCode code, bool single = false) => "uf_ur_" + code.Key + (single ? SingleTag : "");

        /// <summary>Suffix of the single-precision variant of a generated kernel (not <see cref="Kernels.SingleSuffix"/>: that one names the
        /// kernels of the shared single program).</summary>
        public const string SingleTag = "_s";

        private static readonly Regex Literal = new Regex(@"(?<![A-Za-z0-9_.])(\d+\.\d*([Ee][+-]?\d+)?|\d+[Ee][+-]?\d+)(?![A-Za-z0-9_.])", RegexOptions.Compiled);

        /// <summary>A C expression written for double, with every floating-point literal made a float one.</summary>
        internal static string FloatLiterals(string expression) => Literal.Replace(expression, "$1f");

        /// <summary>
        /// Program body. Arguments: T (field in time, component y at block), n, M (rows), block (= M n), scalar,
        /// A (the intensity divisor: 1-D Aeff, spatial 1), tn (time of each natural index, s), t_arrival, z, L, omega0, lambda0,
        /// aeff (1-D effective area), px / py / pa (per-row x, y, area; read when perRow), spatial (0 / 1), F (running fluence,
        /// read when useF), U (out).
        /// </summary>
        public static string Source(DeviceResponseCode code, bool single = false)
        {
            string re = single ? FloatLiterals(code.Re) : code.Re, im = single ? FloatLiterals(code.Im) : code.Im;
            string source = @"
KERNEL void " + Name(code, single) + @"(G const cplx* T, int n, int M, int block, int scalar, double A, G const double* tn,
    double v_t_arrival, double v_z, double v_L, double v_omega0, double v_lambda0, double aeff,
    G const double* px, G const double* py, G const double* pa, int perRow, double v_spatial, G const double* F, int useF, G cplx* U)
{
    for (int g = GID; g < block; g += GSZ) {
        int r = g / n, i = g - r * n;
        double v_t = tn[i];
        double v_t_lab = v_t + v_t_arrival;
        cplx ax = T[g];
        cplx ay = scalar ? C2(RL(0.0), RL(0.0)) : T[block + g];
        double v_Ix = cabs2(ax) / A, v_Iy = cabs2(ay) / A;
        double v_I = v_Ix + v_Iy, v_I_inst = v_I, v_E = RL(0.0);
        double v_Aeff = perRow ? pa[r] : aeff;
        double v_x = perRow ? px[r] : 0.0, v_y = perRow ? py[r] : 0.0;
        double v_r = sqrt(v_x * v_x + v_y * v_y), v_theta = atan2(v_y, v_x);
        double v_F = useF ? F[g] : 0.0;
        (void)v_t_lab; (void)v_I_inst; (void)v_E; (void)v_Aeff; (void)v_r; (void)v_theta; (void)v_F;
        (void)v_z; (void)v_L; (void)v_omega0; (void)v_lambda0; (void)v_spatial;
        U[g] = C2(" + re + @", " + im + @");
    }
}
";
            // the single program has no double: the variables are real (float)
            return single ? source.Replace("double", "real") : source;
        }

        public static string FieldName(DeviceResponseCode code) => "uf_urf_" + code.Key;

        /// <summary>The carrier-resolved variant (FieldProblem): T is the analytic signal a(t) (one row of n samples), A = 2 aeff gives
        /// the envelope intensity, I_inst = Re(a)^2 / aeff and E = Re a.</summary>
        public static string FieldSource(DeviceResponseCode code) => @"
KERNEL void " + FieldName(code) + @"(G const cplx* T, int n, double aeff, G const double* tn,
    double v_t_arrival, double v_z, double v_L, double v_omega0, double v_lambda0, G const double* F, int useF, G cplx* U)
{
    for (int i = GID; i < n; i += GSZ) {
        double v_t = tn[i];
        double v_t_lab = v_t + v_t_arrival;
        cplx ax = T[i];
        double v_Ix = cabs2(ax) / (2.0 * aeff), v_Iy = 0.0;
        double v_I = v_Ix, v_I_inst = ax.x * ax.x / aeff, v_E = ax.x;
        double v_Aeff = aeff;
        double v_x = 0.0, v_y = 0.0, v_r = 0.0, v_theta = 0.0, v_spatial = 0.0;
        double v_F = useF ? F[i] : 0.0;
        (void)v_t_lab; (void)v_Iy; (void)v_I; (void)v_I_inst; (void)v_E; (void)v_Aeff; (void)v_x; (void)v_y; (void)v_r; (void)v_theta; (void)v_F;
        (void)v_z; (void)v_L; (void)v_omega0; (void)v_lambda0; (void)v_spatial;
        U[i] = C2(" + code.Re + @", " + code.Im + @");
    }
}
";

        public static string PrepareField(GpuStream s, DeviceResponseCode code)
        {
            string name = FieldName(code);
            s.Context.EnsureProgram(name, FieldSource(code));
            return name;
        }

        /// <summary>Compile the program for <paramref name="code"/> on the stream's device (once) and return the kernel name.</summary>
        public static string Prepare(GpuStream s, DeviceResponseCode code, bool single = false)
        {
            string name = Name(code, single);
            s.Context.EnsureProgram(name, Source(code, single), single);
            return name;
        }
    }
}
