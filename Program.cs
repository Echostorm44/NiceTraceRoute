using Spectre.Console;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;

namespace NiceTraceRoute;

class Program
{
	static async Task<int> Main(string[] args)
	{
		var config = ParseArguments(args);
		if (config == null)
		{
			return 1;
		}
		AnsiConsole.WriteLine();
		AnsiConsole.MarkupLine($"[blue]Target:[/] [yellow]{config.Target}[/]");
		AnsiConsole.MarkupLine($"[blue]Max Hops:[/] {config.MaxHops} | [blue]Timeout:[/] {config.Timeout}ms | [blue]Probes:[/] {config.ProbesPerHop} | [blue]Protocol:[/] {(config.UseIPv6 ? "IPv6" : "IPv4")} | [blue]{(config.DoNotResolveHostNames ? "Do Not Resolve Hostnames" : "Resolve Hostnames")}[/]");
		AnsiConsole.WriteLine();

		IPAddress? targetIp = await ResolveHost(config.Target, config.UseIPv6);
		if (targetIp == null)
		{
			return 1;
		}

		AnsiConsole.MarkupLine($"[green]✓ Resolved to:[/] {targetIp} [dim]({(targetIp.AddressFamily == AddressFamily.InterNetworkV6 ? "IPv6" : "IPv4")})[/]");
		AnsiConsole.Write(new Rule("[blue]Starting Trace[/]").RuleStyle("grey").LeftJustified());
		AnsiConsole.WriteLine();

		bool reachedTarget = false;

		for (int ttl = 1; ttl <= config.MaxHops; ttl++)
		{
			var result = await AnsiConsole.Status()
                .Spinner(Spinner.Known.Sand)
                .SpinnerStyle(Style.Parse("yellow"))
                .StartAsync($"[yellow]Probing hop {ttl}...[/]", async ctx =>
				{
					return await ProbeHop(targetIp, ttl, config.Timeout, config.ProbesPerHop, 
						ctx, config.DoNotResolveHostNames);
				});

			LogHopResult(ttl, result, config.ProbesPerHop);

			if (result.Address?.Equals(targetIp) == true)
			{
				reachedTarget = true;
				AnsiConsole.WriteLine();
				AnsiConsole.Write(new Rule("[blue]Trace Complete[/]").RuleStyle("grey").LeftJustified());
				AnsiConsole.MarkupLine($"[green]✓ Reached destination in {ttl} hops![/]");
				break;
			}

			if (config.DelayBetweenHops > 0)
			{
				await Task.Delay(config.DelayBetweenHops);
			}
		}

		if (!reachedTarget)
		{
			AnsiConsole.WriteLine();
			AnsiConsole.Write(new Rule("[yellow]Trace Incomplete[/]").RuleStyle("yellow").LeftJustified());
			AnsiConsole.MarkupLine("[yellow]⚠ Max hops reached. Target not found.[/]");
		}

		return 0;
	}

	static void LogHopResult(int ttl, HopResult result, int probesPerHop)
	{
		var hopNumber = $"[blue]{ttl,3}[/]";
		string ipAndHostname = "[dim]Request timed out[/]";
		if(result.Address != null && result.Status != IPStatus.TimedOut)
		{
			var ipAddy = $"[green]{result.Address,17}[/]";
			var hostname = result.Hostname != null ? $"[blue]{result.Hostname.EscapeMarkup()}[/]" : "";
			var hostnameDisplay = !string.IsNullOrEmpty(hostname) ? $" ({hostname})" : "";
			ipAndHostname = $"{ipAddy}{hostnameDisplay}";
		}
		var rttDisplay = "";
		if (result.RoundTripTimes.Count > 0)
		{
			foreach (var trip in result.RoundTripTimes)
			{
				var workingRtt = trip < 2 ? 1 : trip;
				string lessThanZero = workingRtt == 1 ? "<" : "";
				rttDisplay += result.Status == IPStatus.TimedOut ? $"[dim]{"*",8}[/]  " 
					: $"[yellow]{lessThanZero + workingRtt,6}ms[/]  ";
			}
		}

		AnsiConsole.MarkupLine($"{hopNumber} {rttDisplay}  {ipAndHostname}");
	}

	static TraceConfig? ParseArguments(string[] args)
	{
		if (args.Length == 0)
		{
			ShowHelp();
			return null;
		}

		var config = new TraceConfig { Target = args[0].Trim() };

		for (int i = 1; i < args.Length; i++)
		{
			switch (args[i].ToLower())
			{
				case "-h" when i + 1 < args.Length:
				{
					config.MaxHops = int.Parse(args[++i]);
				}
					break;
				case "-t" when i + 1 < args.Length:
				{
					config.Timeout = int.Parse(args[++i]);
				}
					break;
				case "-p" when i + 1 < args.Length:
				{
					config.ProbesPerHop = int.Parse(args[++i]);
				}
					break;
				case "-d" when i + 1 < args.Length:
				{
					config.DelayBetweenHops = int.Parse(args[++i]);
				}
					break;
				case "-6":
				case "--ipv6":
				{
					config.UseIPv6 = true;
				}
					break;
				case "-n":
				{
					config.DoNotResolveHostNames = true;
				}
					break;
				case "--help":
				{
					ShowHelp();
				}
					return null;
			}
		}

		return config;
	}

	static void ShowHelp()
	{
		AnsiConsole.Write(new FigletText("Nice TraceRoute").Color(Color.White));
		AnsiConsole.MarkupLine("[blue]A nice traceroute[/]\r\n");
		AnsiConsole.MarkupLine("[yellow]Usage:[/] NiceTraceRoute <target> options\r\n");

		var table = new Table()
            .Border(TableBorder.Rounded)
            .AddColumn("[blue]Option[/]")
            .AddColumn("[blue]Description[/]")
            .AddColumn("[blue]Default[/]");

		table.AddRow("[yellow]-n[/]", "Do not resolve addresses to hostnames", "false");
		table.AddRow("[yellow]-h <hops>[/]", "Maximum number of hops", "40");
		table.AddRow("[yellow]-t <ms>[/]", "Timeout per probe in milliseconds", "5000");
		table.AddRow("[yellow]-p <count>[/]", "Number of probes per hop", "1");
		table.AddRow("[yellow]-d <ms>[/]", "Delay between hops in milliseconds", "0");
		table.AddRow("[yellow]-6, --ipv6[/]", "Use IPv6 instead of IPv4", "false");
		table.AddRow("[yellow]--help[/]", "Show this help message", "");

		AnsiConsole.Write(table);
		AnsiConsole.MarkupLine("\r\n[blue]Example:[/] NiceTraceRoute google.com -h 20 -t 3000 -p 4");
		AnsiConsole.MarkupLine("[blue]Example:[/] NiceTraceRoute google.com -6");
	}

	static async Task<IPAddress?> ResolveHost(string target, bool useIPv6)
	{
		try
		{
			if (IPAddress.TryParse(target, out var ip))
			{
				return ip;
			}

			return await AnsiConsole.Status()
                .Spinner(Spinner.Known.Dots)
                .StartAsync($"[yellow]Resolving {target}...[/]", async ctx =>
				{
					var addresses = await Dns.GetHostAddressesAsync(target);

					var filtered = addresses.Where(a =>
                        useIPv6 ? a.AddressFamily == AddressFamily.InterNetworkV6
                                : a.AddressFamily == AddressFamily.InterNetwork).ToArray();

					if (filtered.Length == 0)
					{
						AnsiConsole.MarkupLine($"[yellow]⚠ No {(useIPv6 ? "IPv6" : "IPv4")} address found, trying other protocol...[/]");
						return addresses.Length > 0 ? addresses[0] : null;
					}

					return filtered[0];
				});
		}
		catch (Exception ex)
		{
			AnsiConsole.MarkupLine($"[red]✗ Failed to resolve host:[/] {ex.Message}");
			return null;
		}
	}

	static async Task<HopResult> ProbeHop(IPAddress target, int ttl, int timeout, 
		int probes, StatusContext ctx, bool doNotResolveHostNames)
	{
		var result = new HopResult();
		using var ping = new Ping();
		var options = new PingOptions(ttl, true);

		for (int i = 0; i < probes; i++)
		{
			int timeoutSeconds = timeout / 1000;
			string dashesProgressBar = new string('-', timeoutSeconds);
			ctx.Status($"[yellow]Hop {ttl} - Probe {i + 1}/{probes}[/] [grey]{dashesProgressBar}[/]");
			try
			{
				var pingTask = ping.SendPingAsync(target, timeout, new byte[32], options);
				int progressCounter = 0;
				while (!pingTask.IsCompleted)
				{
					var delay = Task.Delay(1000);
					var completed = await Task.WhenAny(pingTask, delay);
					if (completed == pingTask)
					{
						break;
					}
					progressCounter++;
					ctx.Status($"[yellow]Hop {ttl} - Probe {i + 1}/{probes}[/] [blue]{new string('-', Math.Min(progressCounter, timeoutSeconds))}[/][grey]{new string('-', Math.Max(timeoutSeconds - progressCounter, 0))}[/]");
				}

				var reply = await pingTask;

				if (reply.Address != null && !reply.Address.Equals(IPAddress.Any))
				{
					result.Address = reply.Address;
					if (result.Hostname == null && !doNotResolveHostNames)
					{
						ctx.Status($"[yellow]Hop {ttl} - Resolving hostname...[/]");
						try
						{
							var host = await Dns.GetHostEntryAsync(reply.Address);
							result.Hostname = host.HostName;
						}
						catch
						{
						}
					}
				}

				if (reply.Status == IPStatus.Success || reply.Status == IPStatus.TtlExpired)
				{
					result.RoundTripTimes.Add((int)reply.RoundtripTime);
					result.Status = reply.Status;
				}
				else if (reply.Status == IPStatus.TimedOut)
				{
					result.RoundTripTimes.Add(0);
					result.Status = IPStatus.TimedOut;
				}
			}
			catch
			{
				result.Status = IPStatus.TimedOut;
				result.RoundTripTimes.Add(0);
			}
		}

		return result;
	}
}

class TraceConfig
{
	public string Target { get; set; } = "";
	public int MaxHops { get; set; } = 40;
	public int Timeout { get; set; } = 5000;
	public int ProbesPerHop { get; set; } = 1;
	public int DelayBetweenHops { get; set; } = 0;
	public bool UseIPv6 { get; set; } = false;
	public bool DoNotResolveHostNames { get; set; } = false;
}

class HopResult
{
	public IPAddress? Address { get; set; }
	public string? Hostname { get; set; }
	public List<int> RoundTripTimes { get; set; } = new();
	public IPStatus Status { get; set; }
}