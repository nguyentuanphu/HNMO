#ifndef _IEXPLORER_H_
#define _IEXPLORER_H_

#pragma once

#ifndef _WIN32
#include "Core/Utilities/StringUtils.h"
#include <SDL3/SDL_misc.h>
#endif

namespace leaf {
    /* Open URL for default web-browser    */
    /* This function return process handle */
    inline bool OpenExplorer(const std::wstring& url)
    {
#ifndef _WIN32
        // The portability layer's ShellExecute() opens nothing.
        return SDL_OpenURL(StringUtils::WideToNarrow(url.c_str()).c_str());
#else
        // SW_SHOW
		INT_PTR result = (INT_PTR)ShellExecute(NULL, L"open", url.c_str(), NULL, NULL, SW_NORMAL);
		if (result > 32)
            return true;
        return false;
#endif
    }
}

#endif // _IEXPLORER_H_