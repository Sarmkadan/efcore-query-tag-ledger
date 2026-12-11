SELECT [o].[Id] INTO #Recent FROM [Orders] AS [o] WHERE [o].[Placed] >= @__since_0 /* LEAK */
