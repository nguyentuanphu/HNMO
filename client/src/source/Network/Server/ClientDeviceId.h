#pragma once

// Tells the connected game server which computer this is, just before a login: it counts the game windows of one
// computer with it. Nothing is sent when the id cannot be kept in the settings.
void SendClientDeviceId();
