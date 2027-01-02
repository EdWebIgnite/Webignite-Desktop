// A trial, not part of Ignis: does the Mac ask again when a new version reads a key an older one kept?
// kc add|addopen|read <account>. Questions are switched off, so "would ask" comes back as error -25308.
#include <Security/Security.h>
#include <stdio.h>
#include <string.h>
#pragma clang diagnostic ignored "-Wdeprecated-declarations"
const char *version = V;
int main(int n, char **a) {
    SecKeychainSetUserInteractionAllowed(false);
    CFStringRef account = CFStringCreateWithCString(NULL, a[2], kCFStringEncodingUTF8);
    CFMutableDictionaryRef q = CFDictionaryCreateMutable(NULL, 0, &kCFTypeDictionaryKeyCallBacks, &kCFTypeDictionaryValueCallBacks);
    CFDictionarySetValue(q, kSecClass, kSecClassGenericPassword);
    CFDictionarySetValue(q, kSecAttrService, CFSTR("Ignis trial"));
    CFDictionarySetValue(q, kSecAttrAccount, account);
    if (!strncmp(a[1], "add", 3)) {
        CFDataRef d = CFDataCreate(NULL, (const UInt8 *)"secret", 6);
        CFDictionarySetValue(q, kSecValueData, d);
        if (!strcmp(a[1], "addopen")) {
            SecAccessRef access;
            SecAccessCreate(CFSTR("Ignis trial"), NULL, &access);
            CFArrayRef acls;
            SecAccessCopyACLList(access, &acls);
            for (CFIndex i = 0; i < CFArrayGetCount(acls); i++)
                SecACLSetContents((SecACLRef)CFArrayGetValueAtIndex(acls, i), NULL, CFSTR("Ignis trial"), 0);
            CFDictionarySetValue(q, kSecAttrAccess, access);
        }
        OSStatus s = SecItemAdd(q, NULL);
        printf("v%s %s %s: %d\n", version, a[1], a[2], (int)s);
        return s != 0;
    }
    CFDictionarySetValue(q, kSecReturnData, kCFBooleanTrue);
    CFTypeRef got = NULL;
    OSStatus s = SecItemCopyMatching(q, &got);
    printf("v%s read %s: %d %s\n", version, a[2], (int)s, s == 0 ? "NO QUESTION" : s == -25308 ? "WOULD ASK" : "failed");
    return 0;
}
