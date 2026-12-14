#import <Foundation/Foundation.h>
#include <string.h>

// Native network sampling. The caller supplies only fixed sites and DNS tickets.
@interface NScopeRequest : NSObject <NSURLSessionDataDelegate>
@property (nonatomic, strong) NSMutableData *body;
@property (nonatomic, strong) dispatch_semaphore_t done;
@property (nonatomic, strong) NSURL *url;
@property (nonatomic) NSUInteger limit;
@property (nonatomic) NSInteger code;
@property (nonatomic) NSInteger error;
@property (nonatomic) BOOL clipped;
@end

@implementation NScopeRequest
- (void)URLSession:(NSURLSession *)s dataTask:(NSURLSessionDataTask *)task didReceiveResponse:(NSURLResponse *)r
 completionHandler:(void (^)(NSURLSessionResponseDisposition))completion {
    self.code = [(NSHTTPURLResponse *)r statusCode];
    self.url = r.URL;
    completion(NSURLSessionResponseAllow);
}
- (void)URLSession:(NSURLSession *)s dataTask:(NSURLSessionDataTask *)task didReceiveData:(NSData *)data {
    NSUInteger room = self.limit - self.body.length;
    [self.body appendBytes:data.bytes length:MIN(room, data.length)];
    if (data.length > room) { self.clipped = YES; [task cancel]; }
}
- (void)URLSession:(NSURLSession *)s task:(NSURLSessionTask *)task didCompleteWithError:(NSError *)error {
    self.error = self.clipped ? 0 : error.code;
    dispatch_semaphore_signal(self.done);
}
- (void)URLSession:(NSURLSession *)s task:(NSURLSessionTask *)t willPerformHTTPRedirection:(NSHTTPURLResponse *)r
        newRequest:(NSURLRequest *)req completionHandler:(void (^)(NSURLRequest *))completion {
    NSURL *dest = req.URL;
    NSString *host = t.originalRequest.URL.host.lowercaseString;
    BOOL allowedHost = [host isEqualToString:dest.host.lowercaseString] ||
        ([host isEqualToString:@"x.com"] && [dest.host.lowercaseString isEqualToString:@"www.x.com"]) ||
        ([host isEqualToString:@"www.tiktok.com"] && [dest.host.lowercaseString isEqualToString:@"tiktok.com"]);
    BOOL allowed = allowedHost && [dest.scheme isEqualToString:@"https"] &&
        (!dest.port || dest.port.integerValue == 443) && !dest.user && !dest.password;
    completion(allowed ? req : nil);
}
@end

int netscope_get(const char *rawURL, int seconds, void *bytes, int limit, int *size, int *status,
                 char *path, int pathSize, int *clipped) {
    @autoreleasepool {
        NSURL *url = [NSURL URLWithString:[NSString stringWithUTF8String:rawURL]];
        if (![url.scheme isEqual:@"https"] || limit < 1 || seconds < 1 || seconds > 12) return NSURLErrorBadURL;
        NScopeRequest *observer = [NScopeRequest new];
        observer.body = [NSMutableData new];
        observer.done = dispatch_semaphore_create(0);
        observer.limit = limit;
        NSURLSessionConfiguration *config = NSURLSessionConfiguration.ephemeralSessionConfiguration;
        config.URLCache = nil;
        config.HTTPCookieStorage = nil;
        config.HTTPShouldSetCookies = NO;
        config.URLCredentialStorage = nil;
        config.timeoutIntervalForRequest = seconds;
        config.timeoutIntervalForResource = seconds;
        NSURLSession *session = [NSURLSession sessionWithConfiguration:config delegate:observer delegateQueue:nil];
        NSMutableURLRequest *req = [NSMutableURLRequest requestWithURL:url cachePolicy:NSURLRequestReloadIgnoringLocalCacheData timeoutInterval:seconds];
        [req setValue:@"NetScope/1.4.0 (macOS)" forHTTPHeaderField:@"User-Agent"];
        [[session dataTaskWithRequest:req] resume];
        if (dispatch_semaphore_wait(observer.done, dispatch_time(DISPATCH_TIME_NOW, (int64_t)(seconds+1)*NSEC_PER_SEC))) {
            [session invalidateAndCancel];
            return NSURLErrorTimedOut;
        }
        [session finishTasksAndInvalidate];
        *size = (int)observer.body.length;
        if (*size) memcpy(bytes, observer.body.bytes, *size);
        *status = (int)observer.code;
        *clipped = observer.clipped;
        [observer.url.path ?: @"/" getCString:path maxLength:pathSize encoding:NSUTF8StringEncoding];
        return (int)observer.error;
    }
}
