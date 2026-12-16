//---------------------------------------------------------------------
// <copyright file="DataSourceManagerTests.cs" company="Microsoft">
//      Copyright (C) Microsoft Corporation. All rights reserved. See License.txt in the project root for license information.
// </copyright>
//---------------------------------------------------------------------

namespace Microsoft.Test.OData.Tests.Client.ODataWCFServiceTests
{
    using System.ServiceModel;
    using System.Threading.Tasks;
    using Microsoft.Test.OData.Services.ODataWCFService;
    using Microsoft.Test.OData.Services.ODataWCFService.DataSource;
    using Microsoft.Test.OData.Services.PluggableFormat;
    using Xunit;

    public class DataSourceManagerTests
    {
        [Fact]
        public void CurrentDataSourceIsIsolatedBetweenOperationsOnTheSameThread()
        {
            using (var factory = new ChannelFactory<IODataService>(new BasicHttpBinding(), new EndpointAddress("http://localhost/")))
            {
                var channel = (IContextChannel)factory.CreateChannel();
                using (new OperationContextScope(channel))
                {
                    DataSourceManager.EnsureCurrentDataSource<DefaultWCFSvcDataSource>();
                    var original = DataSourceManager.GetCurrentDataSource();
                    Assert.IsType<DefaultWCFSvcDataSource>(original);

                    using (new OperationContextScope(channel))
                    {
                        DataSourceManager.EnsureCurrentDataSource<PayloadValueConverterServiceDataSource>();
                        Assert.IsType<PayloadValueConverterServiceDataSource>(DataSourceManager.GetCurrentDataSource());
                    }

                    Assert.Same(original, DataSourceManager.GetCurrentDataSource());
                }
            }
        }

        [Fact]
        public void CurrentDataSourceFollowsTheOperationAcrossThreads()
        {
            using (var factory = new ChannelFactory<IODataService>(new BasicHttpBinding(), new EndpointAddress("http://localhost/")))
            {
                var channel = (IContextChannel)factory.CreateChannel();
                using (new OperationContextScope(channel))
                {
                    DataSourceManager.EnsureCurrentDataSource<PayloadValueConverterServiceDataSource>();
                    var original = DataSourceManager.GetCurrentDataSource();
                    var operation = OperationContext.Current;

                    Task.Factory.StartNew(() =>
                    {
                        using (new OperationContextScope(operation))
                        {
                            Assert.Same(original, DataSourceManager.GetCurrentDataSource());
                        }
                    }, TaskCreationOptions.LongRunning).GetAwaiter().GetResult();
                }
            }
        }
    }
}
