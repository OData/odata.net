//---------------------------------------------------------------------
// <copyright file="ODataUriParserSettings.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

namespace Microsoft.OData.UriParser
{
    using Microsoft.OData.Core;

    /// <summary>
    /// Settings used by <see cref="ODataUriParser"/>.
    /// </summary>
    public sealed class ODataUriParserSettings
    {
        /// <summary>
        /// Default recursive call limit for Filter
        /// </summary>
        internal const int DefaultFilterLimit = 800;

        /// <summary>
        /// Default recursive call limit for OrderBy
        /// </summary>
        internal const int DefaultOrderByLimit = 800;

        /// <summary>
        /// Default tree depth for Select and Expand
        /// </summary>
        internal const int DefaultSelectExpandLimit = 800;

        /// <summary>
        /// Default maximum combined nesting depth for select and expand query options.
        /// </summary>
        internal const int DefaultMaximumSelectExpandDepth = 100;

        /// <summary>
        /// Default maximum depth of the tree that results from parsing $expand.
        /// </summary>
        internal const int DefaultMaximumExpansionDepth = 100;

        /// <summary>
        /// Default limit for the path parser.
        /// </summary>
        internal const int DefaultPathLimit = 100;

        /// <summary>
        /// Default limit for the search parser.
        /// </summary>
        internal const int DefaultSearchLimit = 100;

        /// <summary>
        /// Default recursive call limit for aggregate expressions.
        /// </summary>
        internal const int DefaultAggregateLimit = 100;

        /// <summary>
        /// the recursive depth of the Syntactic tree for a filter clause
        /// </summary>
        private int filterLimit;

        /// <summary>
        /// the maximum depth of the syntactic tree for an orderby clause
        /// </summary>
        private int orderByLimit;

        /// <summary>
        /// the maximum number of segments in a path
        /// </summary>
        private int pathLimit;

        /// <summary>
        /// the maximum depth of the Syntactic or Semantic tree for a Select or Expand clause
        /// </summary>
        private int selectExpandLimit;

        /// <summary>
        /// The maximum depth of the tree that results from parsing $expand.
        /// </summary>
        private int maxExpandDepth;

        /// <summary>
        /// The maximum combined nesting depth for select and expand query options.
        /// </summary>
        private int maxSelectExpandDepth;

        /// <summary>
        /// The maximum number of <see cref="ExpandedNavigationSelectItem"/> instances that can appear in the tree that results from parsing $expand.
        /// </summary>
        private int maxExpandCount;

        /// <summary>
        /// the maximum depth of the syntactic tree for an search clause
        /// </summary>
        private int searchLimit;

        /// <summary>
        /// the maximum depth of the syntactic tree for aggregate expressions
        /// </summary>
        private int aggregateLimit;

        /// <summary>
        /// Initializes a new instance of <see cref="ODataUriParserSettings"/> with default values.
        /// </summary>
        public ODataUriParserSettings()
        {
            this.FilterLimit = DefaultFilterLimit;
            this.OrderByLimit = DefaultOrderByLimit;
            this.PathLimit = DefaultPathLimit;
            this.SelectExpandLimit = DefaultSelectExpandLimit;
            this.SearchLimit = DefaultSearchLimit;
            this.AggregateLimit = DefaultAggregateLimit;

            this.MaximumSelectExpandDepth = DefaultMaximumSelectExpandDepth;
            this.MaximumExpansionDepth = DefaultMaximumExpansionDepth;
            this.MaximumExpansionCount = int.MaxValue;
            this.EnableParsingKeyAsSegment = true;
            this.AllowUnencodedSlashesInPathLiterals = true;
        }

        internal ODataUriParserSettings Clone()
        {
            return new()
            {
                FilterLimit = this.FilterLimit,
                OrderByLimit = this.OrderByLimit,
                PathLimit = this.PathLimit,
                SearchLimit = this.SearchLimit,
                SelectExpandLimit = this.SelectExpandLimit,
                AggregateLimit = this.AggregateLimit,
                MaximumSelectExpandDepth = this.MaximumSelectExpandDepth,
                MaximumExpansionDepth = this.MaximumExpansionDepth,
                MaximumExpansionCount = this.MaximumExpansionCount,
                EnableParsingKeyAsSegment = this.EnableParsingKeyAsSegment,
                AllowUnencodedSlashesInPathLiterals = this.AllowUnencodedSlashesInPathLiterals
            };
        }

        /// <summary>
        /// Gets or sets the maximum combined nesting depth for nested $select and $expand query options.
        /// </summary>
        /// <remarks>
        /// The default value is 100.
        /// Each transition into a nested $select or $expand option contributes one level on the active parser path.
        /// Sibling branches are counted independently. This limit is enforced before the nested option is parsed.
        /// </remarks>
        public int MaximumSelectExpandDepth
        {
            get
            {
                return this.maxSelectExpandDepth;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.maxSelectExpandDepth = value;
            }
        }

        /// <summary>
        /// Gets or sets the maximum depth of the tree that results from parsing $expand.
        /// </summary>
        /// <remarks>
        /// The default value is 100.
        /// This is enforced while nested $expand options are parsed and validated again after redundant expansions are pruned.
        /// </remarks>
        public int MaximumExpansionDepth
        {
            get
            {
                return this.maxExpandDepth;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.maxExpandDepth = value;
            }
        }

        /// <summary>
        /// Gets or sets the maximum number of <see cref="ExpandedNavigationSelectItem"/> instances that can appear in the tree that results from parsing $expand.
        /// </summary>
        /// <remarks>
        /// This will be validated after parsing completes, and so should not be used to prevent the instantiation of large trees.
        /// Further, redundant expansions will be pruned before validation and will not count towards the maximum.
        /// </remarks>
        public int MaximumExpansionCount
        {
            get
            {
                return this.maxExpandCount;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.maxExpandCount = value;
            }
        }

        /// <summary>
        /// True if url parser support parsing path with key as segment, otherwise false. The default is true.
        /// </summary>
        public bool EnableParsingKeyAsSegment { get; set; }

        /// <summary>
        /// Gets or sets whether unencoded forward slashes inside quoted path literals are treated as data.
        /// </summary>
        /// <remarks>
        /// The default is true for compatibility. Set to false to treat every unencoded forward slash
        /// as a path segment separator, as required by the OData URL conventions.
        /// Percent-encoded slashes remain data in either mode. This setting does not affect query options.
        /// </remarks>
        public bool AllowUnencodedSlashesInPathLiterals { get; set; }

        /// <summary>
        /// Gets or Sets the maximum recursive depth for a select and expand clause, which limits the maximum depth of the tree that can be parsed by the
        /// syntactic parser. This guarantees a set level of performance.
        /// </summary>
        /// <remarks>
        /// The number here doesn't necessarily correspond exactly with the actual maximum recursive depth of the syntactic tree,
        /// i.e  a limit of 20 doesn't necessarily mean that a tree will have depth exactly 20, it may have depth 10 (but never over 20).
        /// Think of it more as an upper bound.
        /// </remarks>
        /// <exception cref="ODataException">Throws if the input value is negative.</exception>
        internal int SelectExpandLimit
        {
            get
            {
                return this.selectExpandLimit;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.selectExpandLimit = value;
            }
        }

        /// <summary>
        /// Gets or Sets the limit on the maximum depth of the filter tree that can be parsed by the
        /// syntactic parser. This guarantees a set level of performance.
        /// </summary>
        /// <remarks>
        /// The number here doesn't necessarily correspond exactly with the actual maximum recursive depth of the syntactic tree,
        /// i.e  a limit of 20 doesn't necessarily mean that a tree will have depth exactly 20, it may have depth 10 (but never over 20).
        /// Think of it more as an upper bound.
        /// </remarks>
        /// <exception cref="ODataException">Throws if the input value is negative.</exception>
        internal int FilterLimit
        {
            get
            {
                return this.filterLimit;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.filterLimit = value;
            }
        }

        /// <summary>
        /// Gets or sets the maximum recursive depth for an orderby clause, which limits the maximum depth of the tree that can be parsed by the
        /// syntactic parser. This guarantees a set level of performance.
        /// </summary>
        /// <remarks>
        /// The number here doesn't necessarily correspond exactly with the actual maximum recursive depth of the syntactic tree,
        /// i.e  a limit of 20 doesn't necessarily mean that a tree will have depth exactly 20, it may have depth 10 (but never over 20).
        /// Think of it more as an upper bound.
        /// </remarks>
        /// <exception cref="ODataException">Throws if the input value is negative.</exception>
        internal int OrderByLimit
        {
            get
            {
                return this.orderByLimit;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.orderByLimit = value;
            }
        }

        /// <summary>
        /// Gets or Sets the limit on the maximum number of segments that can be parsed by the
        /// syntactic parser. This guarantees a set level of performance.
        /// </summary>
        /// <remarks>
        /// Unlike Filter, OrderBy, and SelectExpand, this Limit is more concrete, and will
        /// limit the segments to exactly the number that is specified... i.e. a limit of
        /// 20 will throw if and only if there are more than 20 segments in the path.
        /// </remarks>
        /// <exception cref="ODataException">Throws if the input value is negative.</exception>
        internal int PathLimit
        {
            get
            {
                return this.pathLimit;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.pathLimit = value;
            }
        }

        /// <summary>
        /// Gets or sets the maximum recursive depth for an search clause, which limits the maximum depth of the tree that can be parsed by the
        /// syntactic parser. This guarantees a set level of performance.
        /// </summary>
        /// <remarks>
        /// The number here doesn't necessarily correspond exactly with the actual maximum recursive depth of the syntactic tree,
        /// i.e  a limit of 20 doesn't necessarily mean that a tree will have depth exactly 20, it may have depth 10 (but never over 20).
        /// Think of it more as an upper bound.
        /// </remarks>
        /// <exception cref="ODataException">Throws if the input value is negative.</exception>
        internal int SearchLimit
        {
            get
            {
                return this.searchLimit;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.searchLimit = value;
            }
        }

        /// <summary>
        /// Gets or sets the maximum recursive depth for aggregate expressions, which limits the maximum depth of the tree that can be parsed by the
        /// syntactic parser. This guarantees a set level of performance.
        /// </summary>
        /// <exception cref="ODataException">Throws if the input value is negative.</exception>
        public int AggregateLimit
        {
            get
            {
                return this.aggregateLimit;
            }

            set
            {
                if (value < 0)
                {
                    throw new ODataException(SRResources.UriParser_NegativeLimit);
                }

                this.aggregateLimit = value;
            }
        }
    }
}