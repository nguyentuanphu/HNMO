#pragma once

// An element's box where it is drawn on the screen. RmlUi's GetAbsoluteOffset() gives the box before the transforms
// of the element and its ancestors: a HUD the workspace placement scales (the S9 theme's) is drawn elsewhere than that
// box. Rml::Element::Project() maps a window point into that untransformed space; for the 2D scales and translations
// the themes use, three projected points give the map, and its inverse takes the box back to the window.
#include <algorithm>
#include <cmath>
#include <optional>

namespace UI::RmlBridge::ProjectedBox
{
struct Point
{
    float x = 0.f;
    float y = 0.f;
};

struct Box
{
    float left = 0.f, top = 0.f, width = 0.f, height = 0.f;
};

// The window-to-layout map as three samples: where the window points (0, 0), (step, 0) and (0, step) land.
struct Samples
{
    Point origin;
    Point alongX;
    Point alongY;
    float step = 1.f;
};

// The window box of a layout box, from the samples; nullopt when the map can't be inverted (a scale of 0).
inline std::optional<Box> ToWindow(const Samples& samples, const Box& layout)
{
    if (samples.step <= 0.f)
        return std::nullopt;
    // layout = origin + A * window, A's columns the layout steps of a window step along x and along y.
    const float a = (samples.alongX.x - samples.origin.x) / samples.step;
    const float c = (samples.alongX.y - samples.origin.y) / samples.step;
    const float b = (samples.alongY.x - samples.origin.x) / samples.step;
    const float d = (samples.alongY.y - samples.origin.y) / samples.step;
    const float determinant = a * d - b * c;
    if (!std::isfinite(determinant) || std::fabs(determinant) < 1e-6f)
        return std::nullopt;

    auto toWindow = [&](float x, float y) {
        const float dx = x - samples.origin.x;
        const float dy = y - samples.origin.y;
        return Point{(d * dx - b * dy) / determinant, (a * dy - c * dx) / determinant};
    };
    const Point corners[4] = {toWindow(layout.left, layout.top), toWindow(layout.left + layout.width, layout.top),
                              toWindow(layout.left, layout.top + layout.height),
                              toWindow(layout.left + layout.width, layout.top + layout.height)};
    float minX = corners[0].x, maxX = corners[0].x, minY = corners[0].y, maxY = corners[0].y;
    for (const Point& p : corners)
    {
        minX = std::min(minX, p.x);
        maxX = std::max(maxX, p.x);
        minY = std::min(minY, p.y);
        maxY = std::max(maxY, p.y);
    }
    return Box{minX, minY, maxX - minX, maxY - minY};
}

// The window box of an element's layout box: project(point) maps a window point into the element's layout space in
// place and returns false when it can't (Rml::Element::Project()). An element with no transform maps each point to
// itself, so its box comes back unchanged; when the map fails the layout box is kept.
template <class Project>
Box ElementBoxOnWindow(const Box& layout, Project&& project)
{
    constexpr float Step = 1000.f;
    Samples samples;
    samples.step = Step;
    samples.alongX = {Step, 0.f};
    samples.alongY = {0.f, Step};
    if (!project(samples.origin) || !project(samples.alongX) || !project(samples.alongY))
        return layout;
    return ToWindow(samples, layout).value_or(layout);
}
} // namespace UI::RmlBridge::ProjectedBox
