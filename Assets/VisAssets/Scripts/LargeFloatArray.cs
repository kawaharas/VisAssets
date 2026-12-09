using System;

namespace VisAssets
{
	/// <summary>
	/// Read-only values in linear order. A builder publishes storage only after every value has been written.
	/// </summary>
	public sealed class LargeFloatArray
	{
		internal const int ChunkLength = 1 << 20;

		private readonly float[] contiguous;
		private readonly float[][] chunks;

		public int Length { get; }

		private LargeFloatArray(long length)
		{
			if (length < 0 || length > int.MaxValue)
				throw new ArgumentOutOfRangeException(nameof(length));

			Length = checked((int)length);

			if (length <= ChunkLength)
			{
				contiguous = new float[Length];
			}
			else
			{
				int chunkCount = checked((int)((length + ChunkLength - 1L) / ChunkLength));
				chunks = new float[chunkCount][];
			}
		}

		public float this[int index]
		{
			get
			{
				if ((uint)index >= (uint)Length)
					throw new ArgumentOutOfRangeException(nameof(index));

				if (contiguous != null) return contiguous[index];

				return chunks[index / ChunkLength][index % ChunkLength];
			}
		}

		/// <summary>
		/// Copies exactly the destination span's length, beginning at the specified logical index.
		/// </summary>
		public void CopyTo(int sourceIndex, Span<float> destination)
		{
			if ((uint)sourceIndex > (uint)Length)
				throw new ArgumentOutOfRangeException(nameof(sourceIndex));
			if (destination.Length > Length - sourceIndex)
				throw new ArgumentException("The requested range exceeds the stored values.", nameof(destination));

			if (contiguous != null)
			{
				contiguous.AsSpan(sourceIndex, destination.Length).CopyTo(destination);
				return;
			}

			while (!destination.IsEmpty)
			{
				float[] chunk = chunks[sourceIndex / ChunkLength];
				int offset = sourceIndex % ChunkLength;
				int count = Math.Min(destination.Length, chunk.Length - offset);
				chunk.AsSpan(offset, count).CopyTo(destination);
				sourceIndex += count;
				destination = destination.Slice(count);
			}
		}

		/// <summary>
		/// Appends values in order and transfers the finished storage without a whole-array copy.
		/// </summary>
		public sealed class Builder
		{
			private LargeFloatArray storage;
			private int written;

			public Builder(long length)
			{
				storage = new LargeFloatArray(length);
			}

			public void Append(ReadOnlySpan<float> source)
			{
				var target = storage ?? throw new InvalidOperationException("The builder has already published its values.");
				if (source.Length > target.Length - written)
					throw new ArgumentException("The input exceeds the remaining value capacity.", nameof(source));

				int next = written;
				if (target.contiguous != null)
				{
					source.CopyTo(target.contiguous.AsSpan(next, source.Length));
					next += source.Length;
				}
				else
				{
					while (!source.IsEmpty)
					{
						int chunkIndex = next / ChunkLength;
						int offset = next % ChunkLength;
						float[] chunk = target.chunks[chunkIndex];
						if (chunk == null)
						{
							long remaining = target.Length - (long)chunkIndex * ChunkLength;
							int chunkLength = checked((int)Math.Min(ChunkLength, remaining));
							chunk = new float[chunkLength];
							target.chunks[chunkIndex] = chunk;
						}

						int count = Math.Min(source.Length, chunk.Length - offset);
						source.Slice(0, count).CopyTo(chunk.AsSpan(offset, count));
						next += count;
						source = source.Slice(count);
					}
				}

				written = next;
			}

			public LargeFloatArray Build()
			{
				var result = storage ?? throw new InvalidOperationException("The builder has already published its values.");
				if (written != result.Length)
					throw new InvalidOperationException("All values must be written before building the array.");

				storage = null;
				return result;
			}
		}
	}
}
