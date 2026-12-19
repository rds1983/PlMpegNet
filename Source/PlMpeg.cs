using System;
using System.IO;
using System.Runtime.InteropServices;
using Hebron.Runtime;

namespace PlMpegNet
{
	public static unsafe partial class PlMpeg
	{
		private class ReadContext
		{
			public Stream _inputStream;
#if NETSTANDARD2_0
			private byte[] _readBuffer;
#endif

			public ReadContext(Stream stream)
			{
				_inputStream = stream ?? throw new NullReferenceException(nameof(stream));
			}

			public void LoadCallback(plm_buffer_t buffer)
			{
				if (buffer.discard_read_bytes == 1)
				{
					plm_buffer_discard_read_bytes(buffer);
				}

				var bytesAvailable = (int)(buffer.capacity - buffer.length);
				var bytesRead = Read(buffer.bytes + buffer.length, bytesAvailable);
				if (bytesRead > 0)
				{
					buffer.length += (ulong)bytesRead;
				}
				else
				{
					buffer.has_ended = 1;
				}
			}

			/// <summary>
			/// Reads until count bytes are read or the stream ends, as Stream.Read may return fewer bytes
			/// than requested before the end, which the decoder would treat as the end of the data.
			/// </summary>
			private int Read(byte* output, int count)
			{
#if NETSTANDARD2_0
				// Stream.Read(Span<byte>) is not available, so read into a managed buffer and copy it over
				if (_readBuffer == null || _readBuffer.Length < count)
				{
					_readBuffer = new byte[count];
				}
#endif

				var total = 0;
				while (total < count)
				{
#if NETSTANDARD2_0
					var bytesRead = _inputStream.Read(_readBuffer, total, count - total);
#else
					var bytesRead = _inputStream.Read(new Span<byte>(output + total, count - total));
#endif
					if (bytesRead <= 0)
					{
						break;
					}

					total += bytesRead;
				}

#if NETSTANDARD2_0
				if (total > 0)
				{
					Marshal.Copy(_readBuffer, 0, (IntPtr)output, total);
				}
#endif

				return total;
			}

			public void SeekCallback(plm_buffer_t buffer, ulong offset)
			{
				_inputStream.Seek((long)offset, SeekOrigin.Begin);
			}

			public ulong TellCallback(plm_buffer_t buffer)
			{
				return (ulong)_inputStream.Position;
			}
		}

		private static void LoadCallback(plm_buffer_t buffer, object user)
		{
			var context = (ReadContext)user;
			context.LoadCallback(buffer);
		}

		private static void SeekCallback(plm_buffer_t buffer, ulong offset, object user)
		{
			var context = (ReadContext)user;
			context.SeekCallback(buffer, offset);
		}

		private static ulong TellCallback(plm_buffer_t buffer, object user)
		{
			var context = (ReadContext)user;
			return context.TellCallback(buffer);
		}

		public static plm_t plm_create_with_stream(Stream stream)
		{
			if (stream == null)
			{
				throw new ArgumentNullException(nameof(stream));
			}

			var size = stream.Seek(0, SeekOrigin.End);
			var length = stream.Position;
			stream.Seek(0, SeekOrigin.Begin);

			var context = new ReadContext(stream);

			var buffer = plm_buffer_create_with_callbacks(LoadCallback, SeekCallback, TellCallback,
				(ulong)length, context);

			return plm_create_with_buffer(buffer, 1);
		}

		public static plm_t plm_create_with_bytes(byte[] data)
		{
			if (data == null)
			{
				throw new ArgumentNullException(nameof(data));
			}

			// The decoder keeps reading from this memory after this call returns, so it can't point
			// into the managed array: the GC may move or free it. Give the decoder its own copy,
			// which plm_destroy frees.
			var bytes = (byte*)CRuntime.malloc((ulong)data.Length);

			try
			{
				Marshal.Copy(data, 0, (IntPtr)bytes, data.Length);

				return plm_create_with_memory(bytes, (ulong)data.Length, 1);
			}
			catch
			{
				// Nothing owns the copy yet if creating the decoder failed
				CRuntime.free(bytes);
				throw;
			}
		}

		public static short plm_buffer_read_vlc(plm_buffer_t self, plm_vlc_t[] table)
		{
			fixed (plm_vlc_t* ptr = table)
			{
				return plm_buffer_read_vlc(self, ptr);
			}
		}

		public static ushort plm_buffer_read_vlc_uint(plm_buffer_t self, plm_vlc_uint_t[] table)
		{
			fixed (plm_vlc_uint_t* ptr = table)
			{
				return (ushort)plm_buffer_read_vlc(self, (plm_vlc_t*)ptr);
			}
		}

		public static ulong plm_buffer_tell(plm_buffer_t self)
		{
			if (self.tell_callback != null)
			{
				return self.tell_callback(self, self.load_callback_user_data) + (ulong)(self.bit_index >> 3) - (ulong)self.length;
			}

			return self.bit_index >> 3;
		}

		/// <summary>
		/// Checks that dest can hold the converted frame, as the conversion writes through a pointer.
		/// </summary>
		private static void CheckDestination(plm_frame_t frame, byte[] dest, int stride, int bytesPerPixel)
		{
			if (frame == null)
			{
				throw new ArgumentNullException(nameof(frame));
			}

			if (dest == null)
			{
				throw new ArgumentNullException(nameof(dest));
			}

			// Pixels are converted in 2x2 blocks, so an odd last row or column is left out
			long rowBytes = (frame.width & ~1u) * (long)bytesPerPixel;
			long rows = frame.height & ~1u;

			if (stride < rowBytes)
			{
				throw new ArgumentOutOfRangeException(nameof(stride), $"The stride must be at least {rowBytes} bytes for a frame {frame.width} pixels wide.");
			}

			if (rows > 0 && rowBytes > 0 && (rows - 1) * stride + rowBytes > dest.Length)
			{
				throw new ArgumentException($"The array is too small for a {frame.width}x{frame.height} frame with a stride of {stride}.", nameof(dest));
			}
		}

		public static void plm_frame_to_rgb(plm_frame_t frame, byte[] dest, int stride)
		{
			CheckDestination(frame, dest, stride, 3);

			fixed (byte* ptr = dest)
			{
				plm_frame_to_rgb(frame, ptr, stride);
			}
		}

		public static void plm_frame_to_bgr(plm_frame_t frame, byte[] dest, int stride)
		{
			CheckDestination(frame, dest, stride, 3);

			fixed (byte* ptr = dest)
			{
				plm_frame_to_bgr(frame, ptr, stride);
			}
		}

		public static void plm_frame_to_rgba(plm_frame_t frame, byte[] dest, int stride)
		{
			CheckDestination(frame, dest, stride, 4);

			fixed (byte* ptr = dest)
			{
				plm_frame_to_rgba(frame, ptr, stride);
			}
		}

		public static void plm_frame_to_bgra(plm_frame_t frame, byte[] dest, int stride)
		{
			CheckDestination(frame, dest, stride, 4);

			fixed (byte* ptr = dest)
			{
				plm_frame_to_bgra(frame, ptr, stride);
			}
		}

		public static void plm_frame_to_argb(plm_frame_t frame, byte[] dest, int stride)
		{
			CheckDestination(frame, dest, stride, 4);

			fixed (byte* ptr = dest)
			{
				plm_frame_to_argb(frame, ptr, stride);
			}
		}

		public static void plm_frame_to_abgr(plm_frame_t frame, byte[] dest, int stride)
		{
			CheckDestination(frame, dest, stride, 4);

			fixed (byte* ptr = dest)
			{
				plm_frame_to_abgr(frame, ptr, stride);
			}
		}
	}
}
