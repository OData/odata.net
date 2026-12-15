//---------------------------------------------------------------------
// <copyright file="ExpandTreeNormalizer.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Microsoft.OData.UriParser
{
    /// <summary>
    /// Translator from the old expand syntax tree to the new Expand Option syntax tree
    /// </summary>
    internal static class ExpandTreeNormalizer
    {
        /// <summary>
        /// Normalize an expand syntax tree into the new ExpandOption syntax.
        /// </summary>
        /// <param name="treeToNormalize">the tree to normalize</param>
        /// <returns>a new tree, in the new ExpandOption syntax</returns>
        public static ExpandToken NormalizeExpandTree(ExpandToken treeToNormalize)
        {
            if (treeToNormalize == null)
            {
                return null;
            }

            List<ExpandTermToken> terms = treeToNormalize.ExpandTerms.ToList();
            if (terms.Count == 0)
            {
                return new ExpandToken(terms);
            }

            // Only a leaf without selection or expansion can skip recursive normalization.
            if (terms.Count == 1 && terms[0].SelectOption == null && terms[0].ExpandOption == null)
            {
                terms[0].PathToProperty = terms[0].PathToProperty.Reverse();
                return new ExpandToken(terms);
            }

            NormalizationContext context = new NormalizationContext();
            // Reuse the snapshot so even a one-shot root source is consumed only once.
            context.CacheTerms(treeToNormalize, terms);
            // Finish reversing shared paths before using them as dictionary keys.
            context.Normalize(treeToNormalize);
            return CombineTerms(terms, true, context);
        }

        /// <summary>
        /// Invert the all of the paths in an expandToken, such that they are now in the same order as they are present in the
        /// base url
        /// </summary>
        /// <param name="treeToInvert">the tree to invert paths on</param>
        /// <returns>a new tree with all of its paths inverted</returns>
        public static ExpandToken NormalizePaths(ExpandToken treeToInvert)
        {
            if (treeToInvert != null)
            {
                // iterate through each expand term token, and reverse the tree in its path property
                foreach (ExpandTermToken term in treeToInvert.ExpandTerms)
                {
                    term.PathToProperty = term.PathToProperty.Reverse();

                    if (term.SelectOption != null)
                    {
                        term.SelectOption = SelectTreeNormalizer.NormalizeSelectTree(term.SelectOption);
                    }

                    if (term.ExpandOption != null)
                    {
                        term.ExpandOption = NormalizePaths(term.ExpandOption);
                    }
                }
            }

            return treeToInvert;
        }

        /// <summary>
        /// Collapse all redundant terms in an expand tree
        /// </summary>
        /// <param name="treeToCollapse">the tree to collapse</param>
        /// <returns>A new tree with all redundant terms collapsed.</returns>
        public static ExpandToken CombineTerms(ExpandToken treeToCollapse)
        {
            NormalizationContext context = new NormalizationContext();
            return CombineTerms(context.Terms(treeToCollapse), true, context);
        }

        /// <summary>
        /// add a new expandTermToken into an existing token, adding any additional levels and trees along the way.
        /// </summary>
        /// <param name="existingToken">the existing (already expanded) token</param>
        /// <param name="newToken">the new (already expanded) token</param>
        /// <returns>the combined token, or, if the two are mutually exclusive, the same tokens</returns>
        public static ExpandTermToken CombineTerms(ExpandTermToken existingToken, ExpandTermToken newToken)
        {
            Debug.Assert(new PathSegmentTokenEqualityComparer().Equals(existingToken.PathToNavigationProp, newToken.PathToNavigationProp), "Paths should be equal.");

            NormalizationContext context = new NormalizationContext();
            // Groups prefer their final term; this overload prefers existingToken.
            return CombineTermGroup(new List<ExpandTermToken> { newToken, existingToken }, false, context);
        }

        /// <summary>
        /// Combine the child nodes of twoExpandTermTokens into one list of tokens
        /// </summary>
        /// <param name="existingToken">the existing token to to</param>
        /// <param name="newToken">the new token containing terms to add</param>
        /// <returns>a combined list of the all child nodes of the two tokens.</returns>
        public static IEnumerable<ExpandTermToken> CombineChildNodes(ExpandTermToken existingToken, ExpandTermToken newToken)
        {
            if (existingToken.ExpandOption == null && newToken.ExpandOption == null)
            {
                return ODataUtils.GetEmptyArray<ExpandTermToken>();
            }

            return CombineChildNodes(new List<ExpandTermToken> { newToken, existingToken }, false, new NormalizationContext()).ExpandTerms;
        }

        private static ExpandToken CombineTerms(IEnumerable<ExpandTermToken> terms, bool normalizeChildren, NormalizationContext context)
        {
            Dictionary<PathSegmentToken, List<ExpandTermToken>> index = new Dictionary<PathSegmentToken, List<ExpandTermToken>>(new PathSegmentTokenEqualityComparer());
            List<List<ExpandTermToken>> groups = new List<List<ExpandTermToken>>();
            foreach (ExpandTermToken term in terms)
            {
                if (!index.TryGetValue(term.PathToNavigationProp, out List<ExpandTermToken> group))
                {
                    group = new List<ExpandTermToken>(1);
                    index.Add(term.PathToNavigationProp, group);
                    groups.Add(group);
                }

                group.Add(term);
            }

            List<ExpandTermToken> combined = new List<ExpandTermToken>(groups.Count);
            foreach (List<ExpandTermToken> group in groups)
            {
                combined.Add(CombineTermGroup(group, normalizeChildren, context));
            }

            return new ExpandToken(combined);
        }

        private static ExpandTermToken CombineTermGroup(List<ExpandTermToken> terms, bool normalizeChildren, NormalizationContext context)
        {
            ExpandTermToken preferred = terms[terms.Count - 1];
            if (terms.Count == 1 && (!normalizeChildren || preferred.ExpandOption == null))
            {
                return preferred;
            }

            ExpandToken children = CombineChildNodes(terms, normalizeChildren, context);
            SelectToken selections = CombineSelects(terms, normalizeChildren, context);
            return new ExpandTermToken(preferred.PathToNavigationProp, preferred.FilterOption, preferred.OrderByOptions, preferred.TopOption, preferred.SkipOption, preferred.CountQueryOption, preferred.LevelsOption, preferred.SearchOption, selections, children, preferred.ComputeOption, preferred.ApplyOptions);
        }

        private static ExpandToken CombineChildNodes(List<ExpandTermToken> terms, bool normalizeChildren, NormalizationContext context)
        {
            List<ExpandTermToken> children = new List<ExpandTermToken>();
            // Each original binary merge places the preferred parent's children first.
            for (int i = terms.Count - 1; i >= 0; i--)
            {
                if (terms[i].ExpandOption != null)
                {
                    children.AddRange(context.Terms(terms[i].ExpandOption));
                }
            }

            return CombineTerms(children, normalizeChildren, context);
        }

        private static SelectToken CombineSelects(List<ExpandTermToken> terms, bool normalizeChildren, NormalizationContext context)
        {
            SelectToken selection = null;
            bool distinct = false;
            for (int i = terms.Count - 1; i >= 0; i--)
            {
                if (terms[i].SelectOption != null)
                {
                    if (selection != null)
                    {
                        distinct = true;
                        break;
                    }

                    selection = terms[i].SelectOption;
                    // A single selection is deduplicated only when its parent is rebuilt recursively.
                    distinct = normalizeChildren && terms[i].ExpandOption != null;
                }
            }

            if (selection == null || !distinct)
            {
                return selection;
            }

            HashSet<PathSegmentToken> seen = new HashSet<PathSegmentToken>(new PathSegmentTokenEqualityComparer());
            List<PathSegmentToken> paths = new List<PathSegmentToken>();
            for (int i = terms.Count - 1; i >= 0; i--)
            {
                if (terms[i].SelectOption != null)
                {
                    foreach (SelectTermToken term in context.Selections(terms[i].SelectOption))
                    {
                        if (seen.Add(term.PathToProperty))
                        {
                            paths.Add(term.PathToProperty);
                        }
                    }
                }
            }

            return new SelectToken(paths);
        }

        private sealed class NormalizationContext
        {
            private readonly Dictionary<ExpandToken, List<ExpandTermToken>> expands = new Dictionary<ExpandToken, List<ExpandTermToken>>(ReferenceEqualityComparer.Instance);
            private readonly Dictionary<SelectToken, List<SelectTermToken>> selects = new Dictionary<SelectToken, List<SelectTermToken>>(ReferenceEqualityComparer.Instance);
            private readonly HashSet<ExpandTermToken> normalizedTerms = new HashSet<ExpandTermToken>(ReferenceEqualityComparer.Instance);

            public void CacheTerms(ExpandToken token, List<ExpandTermToken> terms)
            {
                expands.Add(token, terms);
            }

            public List<ExpandTermToken> Terms(ExpandToken token)
            {
                IEnumerable<ExpandTermToken> source = token.ExpandTerms;
                if (!expands.TryGetValue(token, out List<ExpandTermToken> terms))
                {
                    terms = source.ToList();
                    expands.Add(token, terms);
                }

                return terms;
            }

            public List<SelectTermToken> Selections(SelectToken token)
            {
                if (!selects.TryGetValue(token, out List<SelectTermToken> terms))
                {
                    terms = token.SelectTerms.ToList();
                    selects.Add(token, terms);
                }

                return terms;
            }

            public void Normalize(ExpandToken token)
            {
                foreach (ExpandTermToken term in Terms(token))
                {
                    if (!normalizedTerms.Add(term))
                    {
                        continue;
                    }

                    term.PathToProperty = term.PathToProperty.Reverse();
                    if (term.SelectOption != null)
                    {
                        NormalizeSelect(term.SelectOption);
                    }

                    if (term.ExpandOption != null)
                    {
                        Normalize(term.ExpandOption);
                    }
                }
            }

            private void NormalizeSelect(SelectToken token)
            {
                foreach (SelectTermToken term in Selections(token))
                {
                    term.PathToProperty = term.PathToProperty.Reverse();
                    if (term.SelectOption != null)
                    {
                        NormalizeSelect(term.SelectOption);
                    }
                }
            }
        }
    }
}
