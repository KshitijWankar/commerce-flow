await using var app=CommerceFlow.Notifications.Worker.NotificationHost.Build(args);
await app.RunAsync();
