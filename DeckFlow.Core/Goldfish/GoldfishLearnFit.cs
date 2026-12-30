namespace DeckFlow.Core.Goldfish;

/// <summary>Fits pilot preferences from observed differences between choices.</summary>
internal sealed class GoldfishLearnFit(double[] values, double[,] covariance, int[] support)
{
    // Why: Shrink estimates for rarely seen cards and keep the solve defined when features coincide.
    private const double RidgePenalty = 1;
    private const int MinimumSupport = 50;

    internal double[] Values { get; } = values;
    internal double[,] Covariance { get; } = covariance;

    /// <summary>Estimates option weights from the supplied training samples.</summary>
    internal static GoldfishLearnFit Fit(ReadOnlySpan<GoldfishLearnSample> samples, int size, int scoreScale,
        int workers, CancellationToken token)
    {
        var normal = new double[size, size];
        var target = new double[size];
        var support = new int[size];
        for (int i = 0; i < size; i++)
        {
            normal[i, i] = RidgePenalty;
        }

        Span<int> contrast = stackalloc int[6];
        foreach (var sample in samples)
        {
            token.ThrowIfCancellationRequested();
            sample.Contrast(contrast);
            double score = (double)sample.ScoreDifference / scoreScale;
            foreach (int term in contrast)
            {
                target[Math.Abs(term)] += sample.Weight * Math.Sign(term) * score;
            }

            Accumulate(normal, contrast, sample.Weight);
            int current = GoldfishLearnFeatures.SupportIndex(sample.Current);
            int alternative = GoldfishLearnFeatures.SupportIndex(sample.Alternative);
            support[current]++;
            if (alternative != current)
            {
                support[alternative]++;
            }
        }

        Factor(normal, token);
        Solve(normal, target, token);
        var meat = new double[size, size];
        foreach (var sample in samples)
        {
            token.ThrowIfCancellationRequested();
            sample.Contrast(contrast);
            double residual = (double)sample.ScoreDifference / scoreScale
                - (sample.Alternative.Value(target) - sample.Current.Value(target));
            double weightedResidual = sample.Weight * residual;
            Accumulate(meat, contrast, weightedResidual * weightedResidual);
        }

        // Why: Solving on both sides gives inverse(normal) * meat * inverse(normal).
        SolveColumns(normal, meat, transpose: false, workers, token);
        SolveColumns(normal, meat, transpose: true, workers, token);
        return new(target, meat, support);
    }

    /// <summary>Checks that the evidence for an option meets the support threshold.</summary>
    internal bool IsSupported(GoldfishLearnTerms terms) =>
        support[GoldfishLearnFeatures.SupportIndex(terms)] >= MinimumSupport;

    /// <summary>Ranks the available choices using the fitted weights.</summary>
    internal int Choose((int Id, GoldfishLearnTerms Terms)[] options, int current)
    {
        var currentTerms = options.First(option => option.Id == current).Terms;
        if (!IsSupported(currentTerms))
        {
            return current;
        }

        int best = current;
        double bestGain = 0;
        foreach (var (id, alternative) in options)
        {
            if (id == current)
            {
                continue;
            }

            if (!IsSupported(alternative))
            {
                continue;
            }

            double gain = alternative.Value(Values) - currentTerms.Value(Values);
            if (gain > bestGain && gain > Error(currentTerms, alternative))
            {
                best = id;
                bestGain = gain;
            }
        }

        return best;
    }

    /// <summary>Measures disagreement between a predicted and observed comparison.</summary>
    internal double Error(GoldfishLearnTerms current, GoldfishLearnTerms alternative)
    {
        Span<int> contrast = stackalloc int[6];
        new GoldfishLearnSample(current, alternative, 0, 0).Contrast(contrast);
        double variance = 0;
        foreach (int row in contrast)
        {
            foreach (int col in contrast)
            {
                variance += Math.Sign(row) * Math.Sign(col) * Covariance[Math.Abs(row), Math.Abs(col)];
            }
        }

        return Math.Sqrt(Math.Max(0, variance));
    }

    /// <summary>Adds one sample’s contribution to the fitting equations.</summary>
    private static void Accumulate(double[,] matrix, ReadOnlySpan<int> contrast, double weight)
    {
        foreach (int row in contrast)
        {
            if (row == 0)
            {
                continue;
            }

            foreach (int col in contrast)
            {
                if (col != 0)
                {
                    matrix[Math.Abs(row), Math.Abs(col)] += Math.Sign(row) * Math.Sign(col) * weight;
                }
            }
        }
    }

    /// <summary>Factors the coefficient matrix for reuse across solves.</summary>
    private static void Factor(double[,] matrix, CancellationToken token)
    {
        for (int row = 0; row < matrix.GetLength(0); row++)
        {
            token.ThrowIfCancellationRequested();
            for (int col = 0; col <= row; col++)
            {
                double value = matrix[row, col];
                for (int k = 0; k < col; k++)
                {
                    value -= matrix[row, k] * matrix[col, k];
                }

                matrix[row, col] = col == row ? Math.Sqrt(value) : value / matrix[col, col];
            }
        }
    }

    /// <summary>Solves the factored system for a set of coefficients.</summary>
    private static void Solve(double[,] factor, double[] values, CancellationToken token)
    {
        for (int i = 0; i < values.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            for (int j = 0; j < i; j++)
            {
                values[i] -= factor[i, j] * values[j];
            }

            values[i] /= factor[i, i];
        }

        for (int i = values.Length - 1; i >= 0; i--)
        {
            token.ThrowIfCancellationRequested();
            for (int j = i + 1; j < values.Length; j++)
            {
                values[i] -= factor[j, i] * values[j];
            }

            values[i] /= factor[i, i];
        }
    }

    /// <summary>Solves the system for multiple right-hand sides.</summary>
    private static void SolveColumns(double[,] factor, double[,] matrix, bool transpose, int workers,
        CancellationToken token)
    {
        int size = matrix.GetLength(0);
        var options = new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = token };
        Parallel.For(0, size, options, () => new double[size], (i, _, column) =>
        {
            for (int j = 0; j < column.Length; j++)
            {
                column[j] = transpose ? matrix[i, j] : matrix[j, i];
            }

            Solve(factor, column, token);
            for (int j = 0; j < column.Length; j++)
            {
                if (transpose)
                {
                    matrix[i, j] = column[j];
                }
                else
                {
                    matrix[j, i] = column[j];
                }
            }

            return column;
        }, _ => { });
    }
}
