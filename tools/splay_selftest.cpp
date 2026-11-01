#include "common/RuntimeState.h"

#include <cstdio>
#include <string>

using namespace openfinger;

int main()
{
    // 1) 不带 splay 的老格式必须仍能解析
    RuntimeFrame base_frame;
    std::string error;
    const std::string base_line =
        "OFRUNTIME,1,2,1,0,0.1,0.2,0.3,0.4,0.5,1,0.0,0.0,0,0,0,0,"
        "1,0,0.1,0.2,0.3,0.4,0.5,1,0.0,0.0,0,0,0,0";
    const bool base_ok = ParseRuntimeFrame(base_line, &base_frame, &error);
    std::printf("老格式解析: %s  %s\n", base_ok ? "OK" : "FAIL", error.c_str());

    // 2) 带 S 块的新格式
    RuntimeFrame frame;
    error.clear();
    const std::string line =
        "OFRUNTIME,7,9,1,0,0.1,0.2,0.3,0.4,0.5,1,0.0,0.0,0,0,0,0,"
        "1,0,0.6,0.7,0.8,0.9,1.0,1,0.0,0.0,0,0,0,0,"
        "S,0.10,-0.20,0.30,-0.40,0.50,-0.10,0.20,-0.30,0.40,-0.50";
    const bool ok = ParseRuntimeFrame(line, &frame, &error);
    std::printf("带 S 块解析: %s  %s\n", ok ? "OK" : "FAIL", error.c_str());

    if (!ok)
    {
        return 1;
    }

    std::printf("seq=%llu left.splay=[", static_cast<unsigned long long>(frame.seq));
    for (const float value : frame.left.splay)
    {
        std::printf(" %.2f", static_cast<double>(value));
    }
    std::printf(" ]\nright.splay=[");
    for (const float value : frame.right.splay)
    {
        std::printf(" %.2f", static_cast<double>(value));
    }
    std::printf(" ]\n");

    std::printf("right.bend[0]=%.2f right.bend[4]=%.2f\n",
                static_cast<double>(frame.right.fingers[0].bend_smoothed),
                static_cast<double>(frame.right.fingers[4].bend_smoothed));

    // 3) 序列化回字符串，确认末尾带 S
    const std::string round_trip = SerializeRuntimeFrame(frame);
    const bool has_block = round_trip.find(",S,") != std::string::npos;
    std::printf("序列化含 S 块: %s\n", has_block ? "YES" : "NO");
    std::printf("尾部: %s\n", round_trip.substr(round_trip.size() > 70 ? round_trip.size() - 70 : 0).c_str());

    return (base_ok && has_block) ? 0 : 2;
}
