#pragma once

// Which kind of server a connection goes to. It decides the packet encryption when the connection is created, so it
// is always passed explicitly: a game server dialled as a connect server sends its login in the clear and the server
// rejects it (the length is not a multiple of the SimpleModulus block).
enum class ConnectionKind
{
    ConnectServer,
    GameServer,
};

// Fallback for an endpoint that only came as host and port (an old launcher's command line, a config.ini without a
// declared role): the classic ports are 44288-44543 for connect servers, anything else is taken as a game server.
// A host that runs the connect server on another port or behind a proxy declares ServerRole in config.ini instead.
inline bool IsGameServerPort(unsigned short Port)
{
    return Port > 0xADFF || Port < 0xAD00;
}

// declaredRole: 0 = not declared, 1 = connect server, 2 = game server (SceneCore g_ServerRole).
inline ConnectionKind ClassifyEndpointKind(unsigned short Port, int declaredRole)
{
    if (declaredRole == 1)
    {
        return ConnectionKind::ConnectServer;
    }
    if (declaredRole == 2)
    {
        return ConnectionKind::GameServer;
    }
    return IsGameServerPort(Port) ? ConnectionKind::GameServer : ConnectionKind::ConnectServer;
}
