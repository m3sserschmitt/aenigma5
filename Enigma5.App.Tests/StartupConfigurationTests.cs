/*
    Aenigma - Federated messaging system
    Copyright © 2023-2026 Romulus-Emanuel Ruja <romulus.ruja@aenigma.ro>

    This file is part of Aenigma project.

    Aenigma is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    Aenigma is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with Aenigma.  If not, see <https://www.gnu.org/licenses/>.
*/

using Enigma5.App.Common;
using Enigma5.App.Hangfire;
using Enigma5.App.Resources.Commands;
using Enigma5.Tests.Base;
using Hangfire;
using Hangfire.Common;
using NSubstitute;

namespace Enigma5.App.Tests;

public class StartupConfigurationTests
{
    // The recurring jobs registered at startup, by id, with the job each one runs.
    private static Dictionary<string, (Job Job, string Cron)> Registered()
    {
        var jobs = Substitute.For<IRecurringJobManager>();
        var registered = new Dictionary<string, (Job, string)>();
        jobs.When(manager => manager.AddOrUpdate(Arg.Any<string>(), Arg.Any<Job>(), Arg.Any<string>(), Arg.Any<RecurringJobOptions>()))
            .Do(call => registered[call.ArgAt<string>(0)] = (call.ArgAt<Job>(1), call.ArgAt<string>(2)));

        StartupConfiguration.RegisterRecurringJobs(jobs, TestConfiguration.Create());

        return registered;
    }

    [Fact]
    public void The_cleanup_jobs_are_registered_at_startup()
    {
        var registered = Registered();

        Assert.Contains(Constants.MessagesCleanupRecurringJob, registered.Keys);
        Assert.Contains(Constants.SharedDataCleanupRecurringJob, registered.Keys);
        Assert.Contains(Constants.FilesCleanupRecurringJob, registered.Keys);
        Assert.Contains(Constants.GraphCleanupRecurringJob, registered.Keys);
    }

    // Also on a node that starts locked, so that a key unlocked from outside the process is noticed by a later run.
    [Fact]
    public void The_network_bridge_job_is_registered_at_startup_without_an_unlock()
    {
        var registered = Registered();

        Assert.True(registered.TryGetValue(Constants.InvokeNetworkBridgeRecurringJob, out var bridge));
        Assert.Equal(Constants.InvokeNetworkBridgeJobInterval, bridge.Cron);
        Assert.Equal(typeof(MediatorHangfireBridge), bridge.Job.Type);
        Assert.IsType<InvokeNetworkBridgeCommand>(Assert.Single(bridge.Job.Args));
    }
}
