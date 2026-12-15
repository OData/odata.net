//---------------------------------------------------------------------
// <copyright file="ODataBatchUtils.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

namespace Microsoft.OData
{
    using Microsoft.OData.Core;
    #region Namespaces
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;

    #endregion Namespaces

    /// <summary>
    /// Helper methods used by the ODataBatchWriter and ODataBatchReader (and related classes).
    /// </summary>
    internal static class ODataBatchUtils
    {
        /// <summary>
        /// Creates the URI for a batch request operation.
        /// </summary>
        /// <param name="uri">The uri to process.</param>
        /// <param name="baseUri">The base Uri to use.</param>
        /// <param name="payloadUriConverter">An optional custom URL converter to convert URLs for writing them into the payload.</param>
        /// <returns>An URI to be used in the request line of a batch request operation. It uses the <paramref name="payloadUriConverter"/>
        /// first and falls back to the default URI building schema if the no URL resolver is specified or the URL resolver
        /// returns null. In the default scheme, the method either returns the specified <paramref name="uri"/> if it was absolute,
        /// or it's combination with the <paramref name="baseUri"/> if it was relative.</returns>
        /// <remarks>
        /// This method will fail if no custom resolution is implemented and the specified <paramref name="uri"/> is
        /// relative and there's no base URI available.
        /// </remarks>
        internal static Uri CreateOperationRequestUri(Uri uri, Uri baseUri, IODataPayloadUriConverter payloadUriConverter)
        {
            Debug.Assert(uri != null, "uri != null");

            Uri resultUri;
            if (payloadUriConverter != null)
            {
                // The resolver returns 'null' if no custom resolution is desired.
                resultUri = payloadUriConverter.ConvertPayloadUri(baseUri, uri);
                if (resultUri != null)
                {
                    return resultUri;
                }
            }

            if (uri.IsAbsoluteUri)
            {
                resultUri = uri;
            }
            else
            {
                if (baseUri == null)
                {
                    string errorMessage = UriUtils.UriToString(uri).StartsWith("$", StringComparison.Ordinal)
                        ? Error.Format(SRResources.ODataBatchUtils_RelativeUriStartingWithDollarUsedWithoutBaseUriSpecified, UriUtils.UriToString(uri))
                        : Error.Format(SRResources.ODataBatchUtils_RelativeUriUsedWithoutBaseUriSpecified, UriUtils.UriToString(uri));
                    throw new ODataException(errorMessage);
                }

                resultUri = UriUtils.UriToAbsoluteUri(baseUri, uri);
            }

            return resultUri;
        }

        /// <summary>
        /// Creates a batch operation stream from the specified batch stream.
        /// </summary>
        /// <param name="batchReaderStream">The batch stream to create the operation read stream for.</param>
        /// <param name="headers">The headers of the current part; based on the header we create different, optimized stream implementations.</param>
        /// <param name="operationListener">The operation listener to be passed to the newly created read stream.</param>
        /// <param name="synchronous">true if the stream is to be created for synchronous operation; false for asynchronous.</param>
        /// <returns>A new <see cref="ODataReadStream"/> instance.</returns>
        internal static ODataReadStream CreateBatchOperationReadStream(
            ODataBatchReaderStream batchReaderStream,
            ODataBatchOperationHeaders headers,
            IODataStreamListener operationListener,
            bool synchronous = true)
        {
            Debug.Assert(batchReaderStream != null, "batchReaderStream != null");
            Debug.Assert(operationListener != null, "operationListener != null");

            // See whether we have a Content-Length header
            string contentLengthValue;
            if (headers.TryGetValue(ODataConstants.ContentLengthHeader, out contentLengthValue))
            {
                int length = Int32.Parse(contentLengthValue, CultureInfo.InvariantCulture);
                if (length < 0)
                {
                    throw new ODataException(Error.Format(SRResources.ODataBatchReaderStream_InvalidContentLengthSpecified, contentLengthValue));
                }

                return ODataReadStream.Create(batchReaderStream, operationListener, length, synchronous);
            }

            return ODataReadStream.Create(batchReaderStream, operationListener, synchronous);
        }

        /// <summary>
        /// Creates a batch operation write stream over the specified output stream.
        /// </summary>
        /// <param name="outputStream">The output stream to create the operation write stream over.</param>
        /// <param name="operationListener">The operation listener to be passed to the newly created write stream.</param>
        /// <param name="synchronous">true if the stream is to be created for synchronous operation; false for asynchronous.</param>
        /// <returns>A new <see cref="ODataWriteStream"/> instance.</returns>
        internal static ODataWriteStream CreateBatchOperationWriteStream(
            Stream outputStream,
            IODataStreamListener operationListener,
            bool synchronous = true)
        {
            Debug.Assert(outputStream != null, "outputStream != null");
            Debug.Assert(operationListener != null, "operationListener != null");

            return new ODataWriteStream(outputStream, operationListener, synchronous);
        }

        /// <summary>
        /// Ensures the specified byte array has capacity for the additional bytes, growing geometrically when needed.
        /// </summary>
        /// <param name="buffer">The byte array to grow.</param>
        /// <param name="numberOfBytesInBuffer">The number of bytes currently in the buffer.</param>
        /// <param name="requiredByteCount">The number of bytes to be added to the array.</param>
        internal static void EnsureArraySize(ref byte[] buffer, int numberOfBytesInBuffer, int requiredByteCount)
        {
            Debug.Assert(buffer != null, "bytes != null");
            Debug.Assert(numberOfBytesInBuffer >= 0, "numberOfBytesInBuffer >= 0");
            Debug.Assert(requiredByteCount >= 0, "byteCount >= 0");

            int remainingUnusedBytesInBuffer = buffer.Length - numberOfBytesInBuffer;
            if (requiredByteCount <= remainingUnusedBytesInBuffer)
            {
                // Still enough room in the buffer to store all required bytes
                return;
            }

            long requiredSize = (long)numberOfBytesInBuffer + requiredByteCount;
            if (requiredSize > Array.MaxLength)
            {
                throw new OutOfMemoryException();
            }

            // Geometric growth avoids quadratic copying when a multipart line spans many buffer refills.
            int newSize = (int)Math.Min(Array.MaxLength, Math.Max((long)buffer.Length * 2, requiredSize));
            byte[] oldBytes = buffer;
            buffer = new byte[newSize];
            Buffer.BlockCopy(oldBytes, 0, buffer, 0, numberOfBytesInBuffer);
        }

        /// <summary>
        /// Validates that the URIs reference of $requestId, if used, is one of the depends-on requests.
        /// The Uri can be either absolute or relative.
        /// Exception is thrown if the request Id reference is not found in the list of depends-on requests.
        /// </summary>
        /// <param name="uri">The Uri to validate the request Id reference.</param>
        /// <param name="dependsOnRequestIds">Enumeration of request Ids used to lookup the request Id reference.</param>
        /// <param name="baseUri">The baseUri used for validation.</param>
        internal static void ValidateReferenceUri(Uri uri, IEnumerable<string> dependsOnRequestIds, Uri baseUri)
        {
            Debug.Assert(uri != null, "uri != null");

            if (UriUtils.UriToString(uri).IndexOf('$', StringComparison.Ordinal) == -1)
            {
                // uri does not use $requestId,
                return;
            }

            string relativePath = null;
            if (uri.IsAbsoluteUri)
            {
                if (baseUri == null)
                {
                    // The absolute Uri can contain $ character followed by name of system resource
                    // such as $all, $metadata, etc, along with an unspecified baseUri. In such cases there are
                    // not reference Uri to validate.
                    return;
                }

                string baseUriString = UriUtils.UriToString(baseUri);
                if (!uri.AbsoluteUri.StartsWith(baseUriString, StringComparison.Ordinal))
                {
                    // Skip validation if uri doesn't start with the baseUri.
                    return;
                }

                relativePath = uri.AbsoluteUri.Substring(baseUriString.Length);
            }
            else
            {
                relativePath = UriUtils.UriToString(uri);
            }

            // Skip the same leading slashes without changing the URI used in diagnostics.
            int start = 0;
            while (start < relativePath.Length && relativePath[start] == '/')
            {
                start++;
            }

            if (start < relativePath.Length && relativePath[start] == '$')
            {
                // If the relative path starts with '$', find the request id reference optionally ended by '/'.
                int idx = relativePath.IndexOf('/', start + 1);

                string referenceId = idx > 0
                    ? relativePath.Substring(start + 1, idx - start - 1)
                    : relativePath.Substring(start + 1);

                // Validate that dependsOn contains the Id reference.
                // Note that the dependsOnRequestIds here is already flattened and consists of individual request
                // ids, therefore it should contain the request id referenced by the Uri.
                if (dependsOnRequestIds == null || !dependsOnRequestIds.Contains(referenceId))
                {
                    throw new ODataException(Error.Format(SRResources.ODataBatchReader_ReferenceIdNotIncludedInDependsOn,
                        referenceId, UriUtils.UriToString(uri),
                        dependsOnRequestIds != null ? string.Join(",", dependsOnRequestIds.ToArray()) : "null"));
                }
            }
        }
    }
}
