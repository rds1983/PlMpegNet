using System;

namespace PlMpegNet
{
	unsafe partial class PlMpeg
	{
		// Hand-written versions of pl_mpeg's plm_frame_to_* functions (skipped by the generator).
		// They give exactly the same output as the C code, about twice as fast: the planes are pinned
		// once per frame and walked with pointers instead of a bounds-checked array access per pixel,
		// and the per-pixel multiplications and clamping come from lookup tables.

		public static void plm_frame_to_rgb(plm_frame_t frame, byte* dest, int stride) =>
			plm_frame_to_color(frame, dest, stride, 3, 0, 1, 2);

		public static void plm_frame_to_bgr(plm_frame_t frame, byte* dest, int stride) =>
			plm_frame_to_color(frame, dest, stride, 3, 2, 1, 0);

		public static void plm_frame_to_rgba(plm_frame_t frame, byte* dest, int stride) =>
			plm_frame_to_color(frame, dest, stride, 4, 0, 1, 2);

		public static void plm_frame_to_bgra(plm_frame_t frame, byte* dest, int stride) =>
			plm_frame_to_color(frame, dest, stride, 4, 2, 1, 0);

		public static void plm_frame_to_argb(plm_frame_t frame, byte* dest, int stride) =>
			plm_frame_to_color(frame, dest, stride, 4, 1, 2, 3);

		public static void plm_frame_to_abgr(plm_frame_t frame, byte* dest, int stride) =>
			plm_frame_to_color(frame, dest, stride, 4, 3, 2, 1);

		private static void plm_frame_to_color(plm_frame_t frame, byte* dest, int stride, int bpp, int ri, int gi, int bi)
		{
			int cols = (int)(frame.width >> 1);
			int rows = (int)(frame.height >> 1);
			int yw = (int)frame.y.width;
			int cw = (int)frame.cb.width;

			if (rows == 0 || cols == 0)
			{
				return;
			}

			// The planes are read through pointers below, so check their sizes once up front.
			// 64-bit products, so a frame with made-up sizes can't overflow past the check.
			if ((long)cols * 2 > yw || cols > cw || cw != (int)frame.cr.width ||
				frame.y.data.Length < (long)rows * 2 * yw ||
				frame.cb.data.Length < (long)rows * cw ||
				frame.cr.data.Length < (long)rows * cw)
			{
				throw new ArgumentException("The frame's planes are smaller than its size.", nameof(frame));
			}

			int step = bpp * 2;

			fixed (byte* yPlane = frame.y.data, cbPlane = frame.cb.data, crPlane = frame.cr.data, clampTable = ColorTables.Clamp)
			fixed (int* yTable = ColorTables.Y, rTable = ColorTables.R, bTable = ColorTables.B, gCbTable = ColorTables.GCb, gCrTable = ColorTables.GCr)
			{
				byte* clamp = clampTable + ColorTables.ClampOffset;

				for (int row = 0; row < rows; row++)
				{
					byte* y0 = yPlane + row * 2 * yw;
					byte* y1 = y0 + yw;
					byte* cbRow = cbPlane + row * cw;
					byte* crRow = crPlane + row * cw;
					byte* d0 = dest + row * 2 * stride;
					byte* d1 = d0 + stride;

					for (int col = 0; col < cols; col++)
					{
						int cr = crRow[col];
						int cb = cbRow[col];
						int r = rTable[cr];
						int g = (gCbTable[cb] + gCrTable[cr]) >> 16;
						int b = bTable[cb];

						int y = yTable[y0[0]];
						d0[ri] = clamp[y + r];
						d0[gi] = clamp[y - g];
						d0[bi] = clamp[y + b];

						y = yTable[y0[1]];
						d0[bpp + ri] = clamp[y + r];
						d0[bpp + gi] = clamp[y - g];
						d0[bpp + bi] = clamp[y + b];

						y = yTable[y1[0]];
						d1[ri] = clamp[y + r];
						d1[gi] = clamp[y - g];
						d1[bi] = clamp[y + b];

						y = yTable[y1[1]];
						d1[bpp + ri] = clamp[y + r];
						d1[bpp + gi] = clamp[y - g];
						d1[bpp + bi] = clamp[y + b];

						y0 += 2;
						y1 += 2;
						d0 += step;
						d1 += step;
					}
				}
			}
		}

		/// <summary>
		/// The terms of pl_mpeg's YCbCr to RGB conversion for every byte value, so that
		/// table[value] gives the same result as the expression in the C code.
		/// </summary>
		private static class ColorTables
		{
			// y + r, y - g and y + b stay within -278..534, so the clamp table covers -384..639
			public const int ClampOffset = 384;

			public static readonly int[] Y = Create(v => ((v - 16) * 76309) >> 16);
			public static readonly int[] R = Create(v => ((v - 128) * 104597) >> 16);
			public static readonly int[] B = Create(v => ((v - 128) * 132201) >> 16);

			// The green term is shifted after the sum, like in the C code, so these stay unshifted
			public static readonly int[] GCb = Create(v => (v - 128) * 25674);
			public static readonly int[] GCr = Create(v => (v - 128) * 53278);

			public static readonly byte[] Clamp = CreateClamp();

			private static int[] Create(Func<int, int> term)
			{
				var table = new int[256];

				for (int v = 0; v < table.Length; v++)
				{
					table[v] = term(v);
				}

				return table;
			}

			private static byte[] CreateClamp()
			{
				var table = new byte[1024];

				for (int i = 0; i < table.Length; i++)
				{
					table[i] = plm_clamp(i - ClampOffset);
				}

				return table;
			}
		}
	}
}
