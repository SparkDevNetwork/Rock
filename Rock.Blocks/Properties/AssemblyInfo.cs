using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo( "Rock.Tests" )]
[assembly: InternalsVisibleTo( "Rock.Tests.Integration" )]

// The following type forwardings were setup in Rock 1.16.0
[assembly:TypeForwardedTo( typeof( Rock.Blocks.IHasCustomActions ) )]
