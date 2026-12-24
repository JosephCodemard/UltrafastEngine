// PopulationKernel.cs -- a device kernel generated per uncoupled user population (Physics.PopulationDeviceSpec): one work-item per
// transverse point walks the samples in time order, evaluates the outputs at the state of the sample and advances the states with the
// CPU's classical RK4 (PopulationRun.IntegrateAlone, RateBound, RateSystem.Rk4Interval) and books what PopulationRun.Finish books.
// Double precision. Verified on PoCL; not on CUDA hardware.
//
// Classes: PopulationKernel
//   Source(spec, name) -> program body (compiled with Kernels.Header)      Prepare(stream, spec) -> kernel name (compiles on first use)
using System.Globalization;
using System.Linq;
using System.Text;
using UltrafastEngine.Physics;

namespace UltrafastEngine.Plugins.Gpu
{
    public static class PopulationKernel
    {
        /// <summary>The kernel of an uncoupled population; with <paramref name="record"/> &gt; 0 the outputs of a coupled one, whose states, rho,
        /// G_ion and G_aval the rk4 kernel recorded (record = 3 + all coupled states; the population's states at 3 + <paramref name="offset"/>).</summary>
        public static string Prepare(GpuStream s, PopulationDeviceSpec p, int record = 0, int offset = 0)
        {
            string body = Source(p, "UF_POPN", record, offset);
            ulong hash = 14695981039346656037UL;
            foreach (char ch in body) hash = unchecked((hash ^ ch) * 1099511628211UL);
            string name = "uf_pop_" + hash.ToString("x16", CultureInfo.InvariantCulture);
            s.Context.EnsureProgram(name, body.Replace("UF_POPN", name));
            return name;
        }

        /// <summary>The rk4 plasma kernel (uf_sp_plasma_rk4 of the shared source) with the states of the coupled populations: the rate
        /// functions of each population and the three hooks the kernel calls.</summary>
        public static string PrepareCoupled(GpuStream s, PopulationDeviceSpec[] pops, int plasmaStates)
        {
            int P = pops.Sum(p => p.States.Length);
            var b = new StringBuilder();
            string N(int v) => v.ToString(CultureInfo.InvariantCulture);
            b.Append("#define UF_POP ").Append(N(P)).Append("\n#define UF_PL_N ").Append(N(plasmaStates + P)).Append('\n');
            b.Append(Part("ionrates")).Append(Part("lnrate"));
            for (int k = 0; k < pops.Length; k++) Functions(b, pops[k], "uf_cp" + N(k));
            b.Append("DEVFN void uf_pop_init(double* y)\n{\n");
            var init = pops.SelectMany(p => p.InitialM3).ToArray();
            for (int q = 0; q < P; q++) b.Append("    y[").Append(N(q)).Append("] = ").Append(Lit(init[q])).Append(";\n");
            b.Append("}\n");
            b.Append("DEVFN void uf_pop_lin(const double* a, const double* c, double s, double* dst)\n{\n")
             .Append("    for (int q = 0; q < 15; q++) dst[q] = s > 0.0 && q != 2 ? a[q] + s * (c[q] - a[q]) : a[q];\n}\n");
            // d rho / dt added by the populations; their rates into dy
            b.Append("DEVFN double uf_pop_derivs(const double* dr, const double* y, double* dy, double rho, double gion, double gaval, int* err)\n{\n")
             .Append("    double d[15], add = 0.0;\n    for (int q = 0; q < 15; q++) d[q] = dr[q];\n    d[12] = rho; d[13] = gion; d[14] = gaval;\n");
            for (int k = 0, at = 0; k < pops.Length; at += pops[k++].States.Length)
            {
                b.Append("    uf_cp").Append(N(k)).Append("_f(d, y + ").Append(N(at)).Append(", dy + ").Append(N(at)).Append(", err);\n");
                if (pops[k].RhoRate != null) b.Append("    { double v = uf_cp").Append(N(k)).Append("_rho(d, y + ").Append(N(at)).Append("); if (!isfinite(v)) *err = 1; add += v; }\n");
            }
            b.Append("    return add;\n}\n");
            // PlasmaRates.MaxRate: the larger rate bound of the two samples and |d rho_rate / d rho|
            b.Append("DEVFN double uf_pop_bounds(const double* a, const double* c, const double* y, double rho, int* err)\n{\n")
             .Append("    double d0[15], d1[15], sum = 0.0;\n    for (int q = 0; q < 15; q++) { d0[q] = a[q]; d1[q] = c[q]; }\n")
             .Append("    d0[12] = rho; d0[13] = 0.0; d0[14] = 0.0; d1[12] = rho; d1[13] = 0.0; d1[14] = 0.0;\n");
            for (int k = 0, at = 0; k < pops.Length; at += pops[k++].States.Length)
            {
                string f = "uf_cp" + N(k), yk = "y + " + N(at);
                b.Append("    sum += fmax(").Append(f).Append("_bound(d0, ").Append(yk).Append(", err), ").Append(f).Append("_bound(d1, ").Append(yk).Append(", err));\n");
                if (pops[k].RhoRate != null)
                    b.Append("    {\n        double r0 = fmax(0.0, rho), h = fmax(fabs(r0) * 1e-6, 1.0);\n        d0[12] = r0; double a0 = ").Append(f).Append("_rho(d0, ").Append(yk).Append(");\n")
                     .Append("        d0[12] = r0 + h; double a1 = ").Append(f).Append("_rho(d0, ").Append(yk).Append("), j = fabs(a1 - a0) / h; d0[12] = rho;\n")
                     .Append("        if (isfinite(j)) sum += j;\n    }\n");
            }
            b.Append("    return sum;\n}\n");
            b.Append(Part("rk4"));
            string body = b.ToString();
            ulong hash = 14695981039346656037UL;
            foreach (char ch in body) hash = unchecked((hash ^ ch) * 1099511628211UL);
            string name = "uf_cpl_" + hash.ToString("x16", CultureInfo.InvariantCulture);
            s.Context.EnsureProgram(name, body.Replace("uf_sp_plasma_rk4", name));
            return name;
        }

        /// <summary>The text between the markers /*&lt;name&gt;*/ and /*&lt;/name&gt;*/ of the shared kernel source.</summary>
        private static string Part(string name)
        {
            string s = Kernels.Body, open = "/*<" + name + ">*/", close = "/*</" + name + ">*/";
            int i = s.IndexOf(open, System.StringComparison.Ordinal), j = s.IndexOf(close, System.StringComparison.Ordinal);
            return s.Substring(i + open.Length, j - i - open.Length);
        }

        private static string Lit(double v) => Models.CompiledExpression.CLiteral(v) ?? "0.0";

        private static string Recorded(int record, int offset, int states, string at)
        {
            var b = new StringBuilder("            G double const* rc = rec + (" + at + ") * " + record.ToString(CultureInfo.InvariantCulture) + ";\n");
            for (int q = 0; q < states; q++) b.Append("            y[" + q.ToString(CultureInfo.InvariantCulture) + "] = rc[" + (3 + offset + q).ToString(CultureInfo.InvariantCulture) + "];\n");
            return b.ToString();
        }

        /// <summary>The device functions name_rQ / _eQ / _hQ / _dn / _dk / _abs / _rho (each expression from the drive values d[] = {I, I_inst, E,
        /// F, t, t_lab, omega0, k0, n0, x, y, z, rho, G_ion, G_aval} and the states), name_f (the rates) and name_bound (PopulationRun.RateBound).</summary>
        private static void Functions(StringBuilder b, PopulationDeviceSpec p, string name)
        {
            int S = p.States.Length;
            string N(int v) => v.ToString(CultureInfo.InvariantCulture);
            // every expression as a function of the drive values d[] = {I, I_inst, E, F, t, t_lab, omega0, k0, n0, x, y, z} and the states
            string[] drive = { "I", "I_inst", "E", "F", "t", "t_lab", "omega0", "k0", "n0", "x", "y", "z", "rho", "G_ion", "G_aval" };
            var head = new StringBuilder();
            for (int k = 0; k < drive.Length; k++) head.Append("    double v_").Append(drive[k]).Append(" = d[").Append(N(k)).Append("]; (void)v_").Append(drive[k]).Append(";\n");
            for (int q = 0; q < S; q++) head.Append("    double v_").Append(p.States[q]).Append(" = y[").Append(N(q)).Append("]; (void)v_").Append(p.States[q]).Append(";\n");
            void Fn(string f, string expr) => b.Append("DEVFN double ").Append(name).Append(f).Append("(const double* d, const double* y)\n{\n").Append(head).Append("    return ").Append(expr ?? "0.0").Append(";\n}\n");
            for (int q = 0; q < S; q++) { Fn("_r" + N(q), p.Rates[q]); Fn("_e" + N(q), p.Emission[q]); Fn("_h" + N(q), p.EmissionEnergy[q]); }
            if (p.RhoRate != null) Fn("_rho", p.RhoRate);
            Fn("_dn", p.Index); Fn("_dk", p.IndexIm); Fn("_abs", p.Absorbed);
            // the rates; a non-finite value raises the error flag (the CPU reports it)
            b.Append("DEVFN void ").Append(name).Append("_f(const double* d, const double* y, double* dy, int* err)\n{\n");
            for (int q = 0; q < S; q++) b.Append("    dy[").Append(N(q)).Append("] = ").Append(name).Append("_r").Append(N(q)).Append("(d, y); if (!isfinite(dy[").Append(N(q)).Append("])) *err = 1;\n");
            b.Append("}\n");
            // PopulationRun.RateBound: the sum of |d f_q / d y_q| by difference quotients
            b.Append("DEVFN double ").Append(name).Append("_bound(const double* d, const double* y, int* err)\n{\n")
             .Append("    double f0[").Append(N(S)).Append("], f1[").Append(N(S)).Append("], yy[").Append(N(S)).Append("], sum = 0.0;\n")
             .Append("    ").Append(name).Append("_f(d, y, f0, err);\n")
             .Append("    for (int q = 0; q < ").Append(N(S)).Append("; q++) yy[q] = y[q];\n")
             .Append("    for (int q = 0; q < ").Append(N(S)).Append("; q++) {\n")
             .Append("        double yq = y[q], h = fmax(fabs(yq) * 1e-6, 1e-30);\n")
             .Append("        yy[q] = yq + h; ").Append(name).Append("_f(d, yy, f1, err); yy[q] = yq;\n")
             .Append("        double j = fabs(f1[q] - f0[q]) / h; if (isfinite(j)) sum += j;\n")
             .Append("    }\n    return sum;\n}\n");
        }

        /// <summary>
        /// Arguments: T (field in time, component y at block, natural FFT order), n, M, vector, time (s, time order), t_arrival, dt, z,
        /// omega0, k0, n0, px, py, refI (refI[0] the peak |E|^2 of the evaluation), accumulate (add to U), U (dn + i dk), res (M x
        /// PopulationDeviceSpec.Stride); with record &gt; 0, rec (M n x record).
        /// </summary>
        public static string Source(PopulationDeviceSpec p, string name, int record = 0, int offset = 0)
        {
            int S = p.States.Length, stride = p.Stride;
            var b = new StringBuilder();
            string N(int v) => v.ToString(CultureInfo.InvariantCulture);
            string D(double v) => Models.CompiledExpression.CLiteral(v) ?? "0.0";
            Functions(b, p, name);
            // dst = the drive at fraction s of the interval a -> c (Lin)
            b.Append("DEVFN void ").Append(name).Append("_lin(const double* a, const double* c, double s, double* dst)\n{\n")
             .Append("    for (int q = 0; q < 15; q++) dst[q] = s > 0.0 && q != 2 ? a[q] + s * (c[q] - a[q]) : a[q];\n}\n");

            b.Append("KERNEL void ").Append(name).Append("(G const cplx* T, int n, int M, int vector, G const double* time, double tArr, double dt, double z,\n")
             .Append("    double omega0, double k0, double n0, G const double* px, G const double* py, G const double* refI, int accumulate, G cplx* U, G double* res")
             .Append(record > 0 ? ", G const double* rec)\n{\n" : ")\n{\n")
             .Append("    int h = n >> 1;\n    long block = (long)M * n;\n    double iFloor = 1e-6 * refI[0];\n")
             .Append("    for (int m = GID; m < M; m += GSZ) {\n        long o = (long)m * n;\n")
             .Append("        double y[").Append(N(S)).Append("], k1[").Append(N(S)).Append("], k2[").Append(N(S)).Append("], k3[").Append(N(S)).Append("], k4[").Append(N(S)).Append("], tmp[").Append(N(S)).Append("], pk[").Append(N(S)).Append("];\n")
             .Append("        double d0[15], d1[15], ds_[15], absorbed = 0.0, emitted = 0.0, loss0 = 0.0, loss1 = 0.0, em0 = 0.0, em1 = 0.0, dark = 0.0, F = 0.0, Iprev = 0.0;\n")
             .Append("        int err = 0, darkAt = 0;\n");
            for (int q = 0; q < S; q++) b.Append("        y[").Append(N(q)).Append("] = ").Append(D(p.InitialM3[q])).Append("; pk[").Append(N(q)).Append("] = y[").Append(N(q)).Append("];\n");
            // the drive of time sample s into dst (F is the running trapezoid of I)
            const string load = @"        {
            int d = @S + h; if (d >= n) d -= n;
            long x = o + d;
            double I = cabs2(T[x]) + (vector ? cabs2(T[block + x]) : 0.0);
            F += (@S > 0 ? 0.5 * (I + Iprev) : 0.0) * dt; Iprev = I;
            @D[0] = I; @D[1] = I; @D[2] = 0.0; @D[3] = F; @D[4] = time[@S]; @D[5] = time[@S] + tArr; @D[6] = omega0; @D[7] = k0; @D[8] = n0;
            @D[9] = px[m]; @D[10] = py[m]; @D[11] = z; @D[12] = 0.0; @D[13] = 0.0; @D[14] = 0.0;
        }
";
            b.Append(load.Replace("@S", "0").Replace("@D", "d0"));
            b.Append("        for (int s = 0; s < n; s++) {\n")
             .Append("            int d = s + h; if (d >= n) d -= n;\n            long x = o + d;\n")
             .Append(record > 0 ? Recorded(record, offset, S, "o + s") + "            d0[12] = rc[0]; d0[13] = rc[1]; d0[14] = rc[2];\n" : "")
             .Append("            double I = d0[0], dn = ").Append(name).Append("_dn(d0, y), dk = ").Append(name).Append("_dk(d0, y), pa = ").Append(name).Append("_abs(d0, y), em = 0.0;\n")
             .Append("            if (!isfinite(dn) || !isfinite(dk) || !isfinite(pa)) err = 1;\n");
            for (int q = 0; q < S; q++)
                if (p.Emission[q] != null) b.Append("            { double v = ").Append(name).Append("_e").Append(N(q)).Append("(d0, y) * ").Append(name).Append("_h").Append(N(q)).Append("(d0, y); if (!isfinite(v)) err = 1; em += v; }\n");
            b.Append("            double loss = 2.0 * k0 * dk * I;\n")
             .Append("            if (I > 0.0 && I >= iFloor) { dk += pa / (2.0 * k0 * I); loss += pa; }\n")
             .Append("            else if (pa != 0.0 && fabs(pa) > fabs(dark)) { dark = pa; darkAt = s; }\n")
             .Append("            { cplx u = accumulate ? U[x] : C2(0.0, 0.0); U[x] = C2(u.x + dn, u.y + dk); }\n")
             .Append("            if (s == 0) { loss0 = loss; em0 = em; } else if (s + 1 < n) { absorbed += loss; emitted += em; }\n")
             .Append("            loss1 = loss; em1 = em;\n");
            for (int q = 0; q < S; q++) b.Append("            pk[").Append(N(q)).Append("] = fmax(pk[").Append(N(q)).Append("], y[").Append(N(q)).Append("]);\n");
            if (record == 0)
            {
                b.Append("            if (s + 1 < n) {\n")
                 .Append(load.Replace("@S", "(s + 1)").Replace("@D", "d1"))
                 .Append("                double rate = fmax(").Append(name).Append("_bound(d0, y, &err), ").Append(name).Append("_bound(d1, y, &err));\n")
                 .Append("                double xs = fabs(rate * dt) / 0.05;\n")
                 .Append("                int nsub = !(xs > 1.0) ? 1 : (!(xs < 1048576.0) ? 1048576 : (int)ceil(xs * (1.0 - 1e-12)));\n")
                 .Append("                double hs = dt / nsub, step = 1.0 / nsub;\n")
                 .Append("                for (int j = 0; j < nsub && !err; j++) {\n")
                 .Append("                    double s0 = j * step, sm = (j + 0.5) * step, s1 = j + 1 == nsub ? 1.0 : (j + 1) * step;\n")
                 .Append("                    ").Append(name).Append("_lin(d0, d1, s0, ds_); ").Append(name).Append("_f(ds_, y, k1, &err);\n")
                 .Append("                    for (int q = 0; q < ").Append(N(S)).Append("; q++) tmp[q] = y[q] + 0.5 * hs * k1[q];\n")
                 .Append("                    ").Append(name).Append("_lin(d0, d1, sm, ds_); ").Append(name).Append("_f(ds_, tmp, k2, &err);\n")
                 .Append("                    for (int q = 0; q < ").Append(N(S)).Append("; q++) tmp[q] = y[q] + 0.5 * hs * k2[q];\n")
                 .Append("                    ").Append(name).Append("_f(ds_, tmp, k3, &err);\n")
                 .Append("                    for (int q = 0; q < ").Append(N(S)).Append("; q++) tmp[q] = y[q] + hs * k3[q];\n")
                 .Append("                    ").Append(name).Append("_lin(d0, d1, s1, ds_); ").Append(name).Append("_f(ds_, tmp, k4, &err);\n")
                 .Append("                    for (int q = 0; q < ").Append(N(S)).Append("; q++) y[q] += hs / 6.0 * (k1[q] + 2.0 * k2[q] + 2.0 * k3[q] + k4[q]);\n")
                 .Append("                }\n")
                 .Append("                for (int q = 0; q < 15; q++) d0[q] = d1[q];\n")
                 .Append("            }\n        }\n");
            }
            else b.Append("            if (s + 1 < n) {\n").Append(load.Replace("@S", "(s + 1)").Replace("@D", "d1")).Append("                for (int q = 0; q < 15; q++) d0[q] = d1[q];\n            }\n        }\n");
            // the end: the trapezoids, the stored energy and the linearity of each emitting state with the light off (d0 is the last sample)
            b.Append("        G double* r = res + (long)m * ").Append(N(stride)).Append(";\n")
             .Append("        double after = 0.0, stored0 = 0.0, stored1 = 0.0, mask = 0.0;\n")
             .Append("        r[0] = (0.5 * (loss0 + loss1) + absorbed) * dt; r[1] = (0.5 * (em0 + em1) + emitted) * dt;\n");
            for (int q = 0; q < S; q++)
                b.Append("        stored0 += ").Append(D(p.StateEnergy[q])).Append(" * ").Append(D(p.InitialM3[q])).Append("; stored1 += ").Append(D(p.StateEnergy[q])).Append(" * y[").Append(N(q)).Append("];\n");
            // with the light off; coupled: rho of the last sample, no generation
            b.Append("        d0[0] = 0.0; d0[1] = 0.0; d0[13] = 0.0; d0[14] = 0.0;\n");
            for (int q = 0; q < S; q++)
            {
                if (p.Emission[q] == null) continue;
                string Q = N(q);
                b.Append("        if (y[").Append(Q).Append("] != 0.0) {\n")
                 .Append("            ").Append(name).Append("_f(d0, y, k1, &err);\n")
                 .Append("            double e0 = ").Append(name).Append("_e").Append(Q).Append("(d0, y), ph = ").Append(name).Append("_h").Append(Q).Append("(d0, y);\n")
                 .Append("            for (int q = 0; q < ").Append(N(S)).Append("; q++) tmp[q] = y[q];\n")
                 .Append("            tmp[").Append(Q).Append("] *= 0.5; ").Append(name).Append("_f(d0, tmp, k2, &err);\n")
                 .Append("            double e1 = ").Append(name).Append("_e").Append(Q).Append("(d0, tmp), gamma = -k1[").Append(Q).Append("] / y[").Append(Q).Append("];\n")
                 .Append("            if (!isfinite(e0) || !isfinite(ph) || !isfinite(e1)) err = 1;\n")
                 .Append("            if (gamma > 0.0 && fabs(k2[").Append(Q).Append("] - 0.5 * k1[").Append(Q).Append("]) <= 1e-9 * fabs(k1[").Append(Q).Append("]) && fabs(e1 - 0.5 * e0) <= 1e-9 * fabs(e0) + 1e-300) after += e0 / gamma * ph;\n")
                 .Append("            else mask += ").Append(D((double)(1L << q))).Append(";\n")
                 .Append("        }\n");
            }
            b.Append("        r[2] = stored1 - stored0; r[3] = after; r[4] = stored0; r[5] = dark; r[6] = darkAt; r[7] = mask; r[8] = err;\n");
            for (int q = 0; q < S; q++) b.Append("        r[").Append(N(PopulationDeviceSpec.Head + q)).Append("] = pk[").Append(N(q)).Append("]; r[").Append(N(PopulationDeviceSpec.Head + S + q)).Append("] = y[").Append(N(q)).Append("];\n");
            b.Append("    }\n}\n");
            return b.ToString();
        }
    }
}
