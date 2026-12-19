#pragma once

#include <cstddef>
#include <cstdlib>
#include <optional>
#include <string>

#ifndef _WIN32
#include <stdlib.h>
#endif

namespace Core::Platform
{
inline constexpr const char* kLoginTicketEnvVar = "HNMO_LOGIN_TICKET";
inline constexpr const char* kLoginUserEnvVar = "HNMO_LOGIN_USER";

inline void SecureWipeString(std::string& value)
{
    if (!value.empty())
    {
        volatile char* ptr = value.data();
        for (std::size_t i = 0; i < value.size(); ++i)
        {
            ptr[i] = '\0';
        }
        value.clear();
    }
}

inline void SecureWipeU16String(std::u16string& value)
{
    if (!value.empty())
    {
        volatile char16_t* ptr = value.data();
        for (std::size_t i = 0; i < value.size(); ++i)
        {
            ptr[i] = u'\0';
        }
        value.clear();
    }
}

struct OneTimeLoginCredentials
{
    std::string username;
    std::string ticket;

    OneTimeLoginCredentials() = default;
    OneTimeLoginCredentials(std::string userValue, std::string ticketValue)
        : username(std::move(userValue)),
          ticket(std::move(ticketValue))
    {
    }
    ~OneTimeLoginCredentials()
    {
        Wipe();
    }

    OneTimeLoginCredentials(const OneTimeLoginCredentials&) = delete;
    OneTimeLoginCredentials& operator=(const OneTimeLoginCredentials&) = delete;
    OneTimeLoginCredentials(OneTimeLoginCredentials&&) noexcept = default;
    OneTimeLoginCredentials& operator=(OneTimeLoginCredentials&& other) noexcept
    {
        if (this != &other)
        {
            Wipe();
            username = std::move(other.username);
            ticket = std::move(other.ticket);
        }
        return *this;
    }

    void Wipe()
    {
        SecureWipeString(username);
        SecureWipeString(ticket);
    }
};

inline void ClearLoginEnvVar(const char* name)
{
#ifdef _WIN32
    _putenv_s(name, "");
#else
    ::unsetenv(name);
#endif
}

inline void ClearOneTimeLoginTicket()
{
    ClearLoginEnvVar(kLoginTicketEnvVar);
    ClearLoginEnvVar(kLoginUserEnvVar);
}

inline std::optional<OneTimeLoginCredentials> ConsumeOneTimeLoginTicket()
{
    const char* rawTicket = std::getenv(kLoginTicketEnvVar);
    const char* rawUser = std::getenv(kLoginUserEnvVar);
    std::string ticket = rawTicket != nullptr ? std::string(rawTicket) : std::string();
    std::string user = rawUser != nullptr ? std::string(rawUser) : std::string();

    // Always wipe both variables immediately — even when only one is populated or
    // the connection state rejects submission — so stale credentials can never replay.
    ClearOneTimeLoginTicket();

    if (ticket.empty() || user.empty())
    {
        SecureWipeString(ticket);
        SecureWipeString(user);
        return std::nullopt;
    }

    return OneTimeLoginCredentials(std::move(user), std::move(ticket));
}
} // namespace Core::Platform
