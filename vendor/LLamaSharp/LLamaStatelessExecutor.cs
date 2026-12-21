using LLama.Abstractions;
using LLama.Common;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using LLama.Exceptions;
using LLama.Native;
using LLama.Transformers;
using Microsoft.Extensions.Logging;

namespace LLama
{
    /// <summary>
    /// This executor infer the input as one-time job. Previous inputs won't impact on the 
    /// response to current input.
    /// </summary>
    public class StatelessExecutor
        : ILLamaExecutor
    {
        private readonly LLamaWeights _weights;
        private readonly IContextParams _params;
        private readonly ILogger? _logger;
        private readonly LLamaBatch _batch;

        /// <inheritdoc />
        public bool IsMultiModal => false;

        /// <inheritdoc />
        public MtmdWeights? ClipModel => default;

        /// <inheritdoc />
        public List<SafeMtmdEmbed> Embeds { get; }

        /// <summary>
        /// The context used by the executor when running the inference.
        /// </summary>
        private LLamaContext? activeContext;
        public LLamaContext Context => activeContext ?? throw new InvalidOperationException("Inference has not started.");

        /// <summary>
        /// If true, applies the default template to the prompt as defined in the rules for <a href="https://github.com/ggerganov/llama.cpp/wiki/Templates-supported-by-llama_chat_apply_template">llama_chat_apply_template</a> template.  
        /// </summary>
        public bool ApplyTemplate { get; init; }
        
        /// <summary>
        /// The system message to use with the prompt. Only used when <see cref="ApplyTemplate" /> is true.
        /// </summary>
        public string? SystemMessage { get; init; }
        public SystemPromptCache? SystemCache { get; init; }
        public Action<int, int>? PromptEvaluated { get; init; }

        
        /// <summary>
        /// Create a new stateless executor which will use the given model
        /// </summary>
        /// <param name="weights"></param>
        /// <param name="params"></param>
        /// <param name="logger"></param>
        public StatelessExecutor(LLamaWeights weights, IContextParams @params, ILogger? logger = null)
        {
            Embeds = [ ];
            _weights = weights;
            _params = @params;
            _logger = logger;
            _batch = new LLamaBatch();

        }


        /// <inheritdoc />
        public async IAsyncEnumerable<string> InferAsync(string prompt, IInferenceParams? inferenceParams = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            // Ensure the context from last time is disposed (it always should be)
            if (activeContext is not null && !Context.NativeHandle.IsClosed)
                Context.Dispose();

            // Create an inference context which will be disposed when this method exits
            using var context = _weights.CreateContext(_params, _logger);
            activeContext = context;

            // Reset the sampling pipeline (if there is one)
            inferenceParams?.SamplingPipeline.Reset();

            // Sanity check inference params
            inferenceParams ??= new InferenceParams();
            if (inferenceParams.TokensKeep > Context.ContextSize)
                throw new ArgumentOutOfRangeException(nameof(inferenceParams), $"TokensKeep ({inferenceParams.TokensKeep}) cannot be larger than ContextSize ({Context.ContextSize})");

            // Create decoders for the token stream
            var decoder = new StreamingTokenDecoder(Context)
            {
                DecodeSpecialTokens = inferenceParams.DecodeSpecialTokens,
            };
            var antiprocessor = new AntipromptProcessor(inferenceParams.AntiPrompts);

            if (ApplyTemplate)
            {
                var template = new LLamaTemplate(_weights.NativeHandle) { AddAssistant = true };
                if (SystemMessage != null) template.Add("system", SystemMessage);

                template.Add("user", prompt);
                prompt = PromptTemplateTransformer.ToModelPrompt(template);
            }
            
            // Tokenize the prompt
            var tokens = Context.Tokenize(prompt, special: true).ToList();

            // Capture the initial prompt length
            var initialPromptLength = tokens.Count;

            // We must track the history of all tokens in this session in case we need to re-prefill the context
            var all_tokens = new List<LLamaToken>(tokens);

            // Evaluate the prompt, in chunks smaller than the max batch size
            var n_past = 0;
            var reused = 0;
            if (SystemCache != null && ApplyTemplate && SystemMessage != null)
            {
                // Render independently so the snapshot never sees user input. BPE boundaries
                // may differ, so verify the exact prefix against the full tokenization.
                var system = new LLamaTemplate(_weights.NativeHandle) { AddAssistant = false };
                system.Add("system", SystemMessage);
                var prefix = Context.Tokenize(PromptTemplateTransformer.ToModelPrompt(system), special: true);
                if (prefix.Length is > 0 and <= 4096 && prefix.Length < tokens.Count &&
                    tokens.Take(prefix.Length).SequenceEqual(prefix))
                {
                    if (SystemCache.Restore(_weights, Context, prefix))
                        reused = prefix.Length;
                    else
                    {
                        var (status, remaining, count) = await Context.DecodeAsync(prefix.ToList(), LLamaSeqId.Zero, _batch, 0, cancellationToken);
                        if (status != DecodeResult.Ok) throw new LLamaDecodeError(status);
                        if (remaining != 0 || count != prefix.Length) throw new InvalidOperationException("Incomplete system prompt.");
                        cancellationToken.ThrowIfCancellationRequested();
                        SystemCache.Capture(_weights, Context, prefix);
                    }
                    n_past = prefix.Length;
                    tokens.RemoveRange(0, n_past);
                }
            }
            var (r, _, past) = await Context.DecodeAsync(tokens, LLamaSeqId.Zero, _batch, n_past, cancellationToken);
            n_past = past;

            if (r != DecodeResult.Ok)
                throw new LLamaDecodeError(r);

            PromptEvaluated?.Invoke(initialPromptLength, reused);

            // Begin loop, evaluating one token at a time
            var maxTokens = inferenceParams.MaxTokens < 0 ? int.MaxValue : inferenceParams.MaxTokens;
            for(var i = 0; i < maxTokens && !cancellationToken.IsCancellationRequested; i++)
            {
                // Sample with the pipeline
                var id = inferenceParams.SamplingPipeline.Sample(Context.NativeHandle, _batch.TokenCount - 1);

                // Check if this token should end generation
                if (id.IsEndOfGeneration(_weights.Vocab))
                    break;

                // Decode this token into text
                decoder.Add(id);
                var decoded = decoder.Read();
                yield return decoded;

                // Check if any of the antiprompts have been generated
                if (antiprocessor.Add(decoded))
                    break;

                tokens.Clear();
                tokens.Add(id);

                // when run out of context
                if (n_past + tokens.Count >= Context.ContextSize)
                {
                    if (inferenceParams.OverflowStrategy == ContextOverflowStrategy.ThrowException)
                    {
                        throw new ContextOverflowException();
                    }

                    var canAddBos = Context.Vocab.ShouldAddBOS;
                    var tokensKeep = inferenceParams.TokensKeep;

                    // number of tokens to keep when resetting context
                    if (tokensKeep < 0 || tokensKeep > initialPromptLength)
                    {
                        tokensKeep = initialPromptLength;
                    }
                    else
                    {
                        tokensKeep += Convert.ToInt32(canAddBos);
                    }

                    var n_left = n_past - tokensKeep;

                    if (n_left <= 0)
                    {
                        throw new ArgumentOutOfRangeException(nameof(inferenceParams), "Cannot truncate context: TokensKeep exceeds or equals the current context size.");
                    }

                    // Safely calculate discard amount using our configured percentage
                    var percentage = Math.Max(0.01f, Math.Min(0.99f, inferenceParams.ContextTruncationPercentage));
                    var n_discard = (int)(n_left * percentage);

                    // Clamp between 1 and n_left
                    n_discard = Math.Max(1, Math.Min(n_discard, n_left));

                    if (Context.NativeHandle.MemoryCanShift)
                    {
                        // Fast path: Attempt the fast native memory shift (works for standard models like Llama 2/3)
                        Context.NativeHandle.MemorySequenceRemove(LLamaSeqId.Zero, tokensKeep, tokensKeep + n_discard);
                        Context.NativeHandle.MemorySequenceAdd(LLamaSeqId.Zero, tokensKeep + n_discard, n_past, -n_discard);
                        n_past -= n_discard;
                        all_tokens.RemoveRange(tokensKeep, n_discard);
                    }
                    else
                    {
                        // Fallback: The model does not support native shifting (e.g., 2D RoPE models).
                        // We must clear the cache and perform a full context re-prefill.
                        _logger?.LogInformation("Model does not support native memory shifting. Falling back to context re-prefill.");

                        all_tokens.RemoveRange(tokensKeep, n_discard);

                        _batch.Clear();
                        Context.NativeHandle.MemoryClear();

                        var (rReprefill, _, pastReprefill) = await Context.DecodeAsync(all_tokens, LLamaSeqId.Zero, _batch, 0);
                        if (rReprefill != DecodeResult.Ok)
                            throw new LLamaDecodeError(rReprefill);

                        n_past = pastReprefill;
                    }
                }

                // Add the new token to our historical tracker
                all_tokens.Add(id);

                // Evaluate with this new token
                _batch.Clear();
                _batch.Add(id, n_past++, LLamaSeqId.Zero, true);
                var returnCode = await context.DecodeAsync(_batch, cancellationToken);
                if (returnCode != 0)
                    throw new LLamaDecodeError(returnCode);
            }
        }
    }
}
